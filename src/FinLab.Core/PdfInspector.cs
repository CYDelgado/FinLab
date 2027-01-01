using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;

namespace FinLab.Core;

public sealed class PdfInspector
{
    public const string Version = "1.0.0-rc.1";
    public const int MaxBytes = 25 * 1024 * 1024;
    public const int MaxPages = 100;
    private const int MaxWords = 60_000;
    private const int MaxPageLetters = 200_000;
    private const int MaxCharacters = 500_000;

    public InspectionReport Inspect(byte[] bytes, CancellationToken cancellationToken = default, ExtractionMode mode = ExtractionMode.Native)
    {
        if (bytes.Length == 0 || bytes.Length > MaxBytes)
            throw new InspectionException("Choose a non-empty PDF no larger than 25 MiB.");
        if (!Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 1024)).Contains("%PDF-", StringComparison.Ordinal))
            throw new InspectionException("The selected file does not look like a PDF.");

        using var pdf = PdfDocument.Open(bytes);
        if (pdf.NumberOfPages is < 1 or > MaxPages)
            throw new InspectionException("This version supports PDFs with 1–100 pages. Split longer files locally.");

        var pages = new List<PageInspection>();
        var layouts = new List<PageLayout>();
        var totalWords = 0;
        var totalCharacters = 0;
        var recovery = new LocalPdfRecovery();
        var ocrPages = 0;
        foreach (var page in pdf.GetPages())
        {
            cancellationToken.ThrowIfCancellationRequested();
            double width=page.Width,height=page.Height;
            var words=new List<PdfWord>();
            var method="native";
            string? note=null;
            double? confidence=null;
            var status="no-text";
            if(mode is ExtractionMode.Native or ExtractionMode.Auto)
            {
                try
                {
                    if(page.Letters.Count>MaxPageLetters)status="unusable-text";
                    else
                    {
                        words=page.GetWords(NearestNeighbourWordExtractor.Instance)
                            .Where(w=>!string.IsNullOrWhiteSpace(w.Text)).Take(MaxWords+1)
                            .Select(w=>new PdfWord(w.Text,w.BoundingBox.Left,w.BoundingBox.Bottom,w.BoundingBox.Width,w.BoundingBox.Height)).ToList();
                        status=TextQuality.Status(words,width,height);
                    }
                }
                catch(Exception) when(!cancellationToken.IsCancellationRequested){status="unusable-text";}
            }

            var tryPoppler=mode==ExtractionMode.Poppler||mode==ExtractionMode.Auto&&status!="text";
            var tryOcr=mode==ExtractionMode.Ocr;
            if(tryPoppler)
            {
                try
                {
                    var recovered=recovery.Text(bytes,page.Number,cancellationToken);
                    var newStatus=TextQuality.Status(recovered.Words,recovered.Width,recovered.Height);
                    if(newStatus=="text"||mode==ExtractionMode.Poppler||status!="text"&&newStatus=="sparse-text")
                    {width=recovered.Width;height=recovered.Height;words=recovered.Words.ToList();status=newStatus;method="poppler";}
                    if(newStatus!="text")note="Alternative extraction did not recover enough readable text.";
                    else note="Recovered with the alternative PDF extractor. Verify against the original.";
                }
                catch(InspectionException ex){note=ex.Message;}
                catch(Exception) when(!cancellationToken.IsCancellationRequested){note="Alternative PDF extraction failed for this page.";}
                tryOcr=mode==ExtractionMode.Auto&&status!="text";
            }
            if(tryOcr)
            {
                if(ocrPages>=LocalPdfRecovery.MaxOcrPages)note="OCR page limit reached. Split the document locally and retry.";
                else
                {
                    ocrPages++;
                    try
                    {
                        var recovered=recovery.Ocr(bytes,page.Number,width,height,cancellationToken);
                        var newStatus=TextQuality.Status(recovered.Words,recovered.Width,recovered.Height);
                        if(newStatus=="text"||mode==ExtractionMode.Ocr||newStatus=="sparse-text"&&status!="text")
                        {width=recovered.Width;height=recovered.Height;words=recovered.Words.ToList();status=newStatus;method="ocr";confidence=recovered.OcrConfidence;}
                        note=newStatus=="text"?"OCR is approximate. Check every date, amount and column against the PDF.":"OCR did not recover enough readable text.";
                    }
                    catch(InspectionException ex){note=ex.Message;}
                    catch(Exception) when(!cancellationToken.IsCancellationRequested){note="Local OCR failed for this page.";}
                }
            }
            if(status=="unusable-text") {words.Clear();note=note is null?"Native text appears corrupt or has implausible coordinates. Try local OCR.":note;}
            if(status=="no-text")words.Clear();
            if(method=="native"&&mode is ExtractionMode.Poppler or ExtractionMode.Ocr){status="unusable-text";words.Clear();}
            // Geometry exported and supplied to parsers remains in page-relative PDF points.
            words=words.Select(w=>new PdfWord(w.Text,Round(w.X),Round(w.Y),Round(w.Width),Round(w.Height))).ToList();
            var chars=words.Sum(w=>w.Text.Length);
            totalWords+=words.Count;totalCharacters+=chars;
            if(totalWords>MaxWords||totalCharacters>MaxCharacters)
                throw new InspectionException("Too much extracted text for one inspection. Split the document locally.");
            var groups = LayoutLines.Group(words);
            var lines = groups.Select((group, i) =>
            {
                var text = LayoutLines.Join(group);
                return new PdfLine(i + 1, Round(group.Average(w => w.Y + w.Height / 2)), text,
                    DocumentHints.IsCandidateMovement(text), group.Count);
            }).ToArray();
            var layout = lines.Select((line, i) => new LineLayout(line.Number, line.Y, line.WordCount,
                    line.CandidateMovement, groups[i].Select(w => new WordLayout(w.X, w.Y, w.Width, w.Height)).ToArray()))
                .ToArray();

            pages.Add(new PageInspection(page.Number, Round(width), Round(height), status, chars, words, lines, method, note, confidence));
            layouts.Add(new PageLayout(page.Number, Round(width), Round(height), status,
                words.Count, lines.Length, lines.Count(l => l.CandidateMovement), layout, method, confidence));
        }

        // Heuristics only. Do not select or persist a bank account based on words in a PDF.
        var textForHints = string.Join("\n", pages.SelectMany(p => p.Lines).Select(l => l.Text));
        var (bank, kind) = DocumentHints.Detect(textForHints);
        var noText = pages.Count(p => p.TextStatus == "no-text");
        var candidates = pages.Sum(p => p.Lines.Count(l => l.CandidateMovement));
        var warnings = new List<string>();
        if (noText > 0) warnings.Add($"{noText} page(s) have no extractable words. They may require OCR or contain only graphics.");
        if (pages.Any(p => p.TextStatus == "sparse-text")) warnings.Add("Some pages have very little text. OCR or visual checking may be needed.");
        if (pages.Any(p=>p.TextStatus=="unusable-text"))warnings.Add("Some pages have unusable text. Movement extraction is blocked until recovered.");
        if (pages.Any(p=>p.ExtractionMethod=="ocr"))warnings.Add("OCR results are estimates. Check all dates, amounts and columns against the original PDF; reconciliation is required.");
        if (pages.Any(p=>p.ExtractionNote is not null&&p.TextStatus!="text"))warnings.Add("Some pages could not be fully recovered. Select those pages to see local recovery instructions.");
        if (bank == "Unknown" && kind != "Invoice") warnings.Add("No recognised bank marker was found. Bank recognition is not guaranteed.");
        if (bank == "Ambiguous") warnings.Add("Multiple bank names were found. Verify the issuer manually.");
        if (kind == "Statement" && candidates == 0) warnings.Add("No date-led movement-like rows found. Check the positional text manually.");
        warnings.Add("Layout, bank hints and candidate rows are heuristic. No banking transactions, balances or invoice totals have been imported.");
        var safeLayout = new LayoutReport(Version, bank, kind, pages.Count, noText, candidates, layouts);
        return new InspectionReport(Version, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            bytes.Length, bank, kind, pages.Count, noText, candidates, pages, warnings, safeLayout);
    }

    private static double Round(double value) => Math.Round(value, 2);
}

public static partial class LayoutLines
{
    // PDF coordinates are points, origin bottom left. Group visually aligned words by midline.
    // Approximate only: wrapped descriptions, rotated pages and multiple columns need dedicated parsers.
    public static IReadOnlyList<IReadOnlyList<PdfWord>> Group(IEnumerable<PdfWord> words)
    {
        var groups = new List<List<PdfWord>>();
        foreach (var word in words.OrderByDescending(w => w.Y + w.Height / 2).ThenBy(w => w.X))
        {
            var center = word.Y + word.Height / 2;
            if (groups.Count > 0)
            {
                var last = groups[^1];
                var reference = last[0];
                var tolerance = Math.Clamp(Math.Min(word.Height, reference.Height) * 0.4, 2, 5);
                if (Math.Abs(center - (reference.Y + reference.Height / 2)) <= tolerance)
                {
                    last.Add(word);
                    continue;
                }
            }
            groups.Add([word]);
        }
        return groups.Select(g => (IReadOnlyList<PdfWord>)g.OrderBy(w => w.X).ToArray()).ToArray();
    }

    public static string Join(IReadOnlyList<PdfWord> words)
    {
        if (words.Count == 0) return "";
        var line = new StringBuilder(words[0].Text);
        for (var i = 1; i < words.Count; i++)
        {
            var previous = words[i - 1];
            var gap = Math.Max(0, words[i].X - previous.X - previous.Width);
            var unit = Math.Clamp(previous.Width / Math.Max(1, previous.Text.Length), 2, 12);
            line.Append(' ', (int)Math.Clamp(Math.Round(gap / unit), 1, 24)).Append(words[i].Text);
        }
        return line.ToString();
    }
}

public static partial class DocumentHints
{
    private static string Fold(string input)
    {
        var normalised = input.Normalize(NormalizationForm.FormD);
        return string.Concat(normalised.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark))
            .Normalize(NormalizationForm.FormC).ToUpperInvariant();
    }

    public static (string Bank, string Kind) Detect(string text)
    {
        var folded = Fold(text);
        // Keep recognition independent of extraction and never treat hints as proof of issuer identity.
        var matches = new List<string>();
        if (Regex.IsMatch(folded, @"\bREVOLUT\b")) matches.Add("Revolut");
        if (Regex.IsMatch(folded, @"\bACTIVO\s*BANK\b")) matches.Add("ActivoBank");
        if (Regex.IsMatch(folded, @"\bNOVO\s*BANCO\b|\bNOVOBANCO\b")) matches.Add("Novo Banco");
        var bank = matches.Count == 0 ? "Unknown" : matches.Count == 1 ? matches[0] : "Ambiguous";
        var invoice = Regex.IsMatch(folded, @"\b(FATURA|FACTURA|INVOICE|RECIBO|RECEIPT)\b");
        var statement = Regex.IsMatch(folded, @"\b(EXTRATO|EXTRACTO|STATEMENT|MOVIMENTOS|ACCOUNT SUMMARY)\b");
        return (bank, statement && !invoice ? "Statement" : invoice && !statement ? "Invoice" : "Unknown");
    }

    public static bool IsCandidateMovement(string text) => DateStart().IsMatch(Fold(text)) && Amount().IsMatch(text);

    [GeneratedRegex(@"^\s*(?:\d{4}[-/]\d{1,2}[-/]\d{1,2}|\d{1,2}[-/.]\d{1,2}(?:[-/.]\d{2,4})?|\d{1,2}\s+[A-Z]{3,}(?:\s+\d{4})?)\b")]
    private static partial Regex DateStart();

    [GeneratedRegex(@"(?<!\d)[+-]?(?:\d{1,3}(?:[. ,\u00A0]\d{3})+|\d+)[,.]\d{2}(?!\d)")]
    private static partial Regex Amount();
}
