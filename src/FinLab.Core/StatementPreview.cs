using System.Globalization;
using System.Text.RegularExpressions;

namespace FinLab.Core;

public sealed record ColumnMapping(string Field, double From, double To);
public sealed record StatementLayout(string Bank, string Currency, string DecimalSeparator, string DateFormat,
    string ValueDateFormat, int? Year, string Order, IReadOnlyList<ColumnMapping> Columns,
    string? OpeningBalance, string? ClosingBalance, bool MergeContinuation = false);
public sealed record SourcePage(int Number, double Width, double Height, IReadOnlyList<PdfWord> Words, int LineOffset = 0);
public sealed record StatementPreviewRequest(StatementLayout Layout, IReadOnlyList<SourcePage> Pages, IReadOnlyList<SourceLineRef>? ExcludedLines = null);
public sealed record SourceLineRef(int Page, int Line);
public sealed record PreviewRow(int Page, int Line, string Status, string RawText, DateOnly? BookingDate,
    DateOnly? ValueDate, string Description, decimal? Amount, decimal? BalanceAfter,
    IReadOnlyList<string> Issues, IReadOnlyList<SourceLineRef> SourceLines, string RunningCheck = "Not checked", bool CanExclude = false);
public sealed record BalancePreview(decimal? Opening, decimal? Closing, decimal? CalculatedClosing,
    decimal? Difference, string Status, int RunningChecks, int RunningMismatches);
public sealed record StatementPreview(string Bank, string Currency, int ParsedCount, int ReviewCount,
    int IgnoredCount, int ContinuationCount, int ExcludedCount, int PagesWithoutText, decimal Credits, decimal Debits,
    decimal Net, BalancePreview Balance, IReadOnlyList<PreviewRow> Rows, IReadOnlyList<string> Warnings);

public sealed partial class ConfigurableStatementParser
{
    private static readonly string[] Fields = ["bookingDate", "valueDate", "description", "amount", "debit", "credit", "balance", "ignore"];
    private static readonly string[] DateFormats = ["dmy", "dm", "dmy2", "iso", "month-en", "month-pt", "month-en-no-year", "month-pt-no-year"];
    private static readonly string[] Currencies = ["EUR", "GBP", "USD", "CHF"];

    public StatementPreview Parse(StatementPreviewRequest request, CancellationToken ct = default)
    {
        if (request.Layout is null || request.Pages is null || request.Pages.Count is < 1 or > PdfInspector.MaxPages)
            throw new InspectionException("Supply a layout and 1–100 extracted pages.");
        var config = request.Layout;
        Validate(config);
        if (request.Pages.Any(p => p is null || p.Words is null || !double.IsFinite(p.Width) ||
            !double.IsFinite(p.Height) || p.Width <= 0 || p.Height <= 0 || p.Number <= 0)
            || request.Pages.Select(p => p.Number).Distinct().Count() != request.Pages.Count)
            throw new InspectionException("Invalid extracted page dimensions or page numbers.");
        if (request.Pages.Sum(p => (long)p.Words.Count) > 60_000)
            throw new InspectionException("Too many words to preview. Inspect a smaller document.");
        if (request.Pages.SelectMany(p => p.Words).Any(w => w is null || w.Text is null || w.Text.Length > 10_000 ||
            !double.IsFinite(w.X) || !double.IsFinite(w.Y) || !double.IsFinite(w.Width) || !double.IsFinite(w.Height) || w.Width < 0 || w.Height < 0))
            throw new InspectionException("Invalid extracted word geometry.");
        if (request.Pages.SelectMany(p => p.Words).Sum(w => (long)w.Text.Length) > 500_000)
            throw new InspectionException("Too much extracted text to preview.");

        decimal? opening = ParseOptionalBalance(config.OpeningBalance, config, "Opening balance");
        decimal? closing = ParseOptionalBalance(config.ClosingBalance, config, "Closing balance");
        var excludes = (request.ExcludedLines ?? []).ToHashSet();
        if (excludes.Count > 10_000 || excludes.Any(x=>x is null || x.Page<=0 || x.Line<=0))
            throw new InspectionException("Invalid excluded source lines.");
        var seenExclusions = new HashSet<SourceLineRef>();
        var rows = new List<PreviewRow>();
        foreach (var page in request.Pages.OrderBy(p => p.Number))
        {
            ct.ThrowIfCancellationRequested();
            var groups = LayoutLines.Group(page.Words);
            int? previousParsed = null;
            double previousY = 0;
            for (int i = 0; i < groups.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var words = groups[i];
                var source = new SourceLineRef(page.Number, i + 1);
                var raw = LayoutLines.Join(words);
                var y = words.Average(w => w.Y + w.Height / 2);
                if (excludes.Contains(source))
                {
                    seenExclusions.Add(source);
                    rows.Add(new PreviewRow(page.Number, i+1, "Excluded", raw, null, null, "", null, null,
                        ["Manually marked as a non-movement by the user."], [source]));
                    previousParsed = null;
                    continue;
                }
                // Assign by each word's midpoint in PDF points. Ranges are half-open.
                var buckets = new Dictionary<string, List<PdfWord>>(StringComparer.Ordinal);
                int outside = 0;
                foreach (var word in words)
                {
                    var midpoint = word.X + word.Width / 2;
                    var col = config.Columns.FirstOrDefault(c => midpoint >= c.From && midpoint < c.To);
                    if (col is null || col.Field == "ignore") { outside++; continue; }
                    if (!buckets.TryGetValue(col.Field, out var list)) buckets[col.Field] = list = [];
                    list.Add(word);
                }
                string Cell(string field) => buckets.TryGetValue(field, out var cell)
                    ? string.Join(" ", cell.Select(w => w.Text)).Trim() : "";
                var date = Cell("bookingDate");
                var desc = Cell("description");
                var hasMoney = new[] {"amount","debit","credit","balance"}
                    .Any(f => TryMoney(Cell(f), config.DecimalSeparator, config.Currency, out _));
                var dateValid = TryDate(date, config.DateFormat, config.Year, out var booking);
                var candidate = dateValid || DateShape().IsMatch(date) || DocumentHints.IsCandidateMovement(raw)
                    || (hasMoney && !string.IsNullOrWhiteSpace(desc) && (Cell("amount") != "" || Cell("debit") != "" || Cell("credit") != ""));
                // A wrapped description is never silently attached. When enabled, require same page,
                // immediately preceding parsed row, close baselines and no words in other columns.
                var continuation = previousParsed.HasValue && buckets.Count == 1 && buckets.ContainsKey("description")
                    && outside == 0 && previousY - y > 0 && previousY - y <= 17;
                if (!candidate && continuation)
                {
                    if (config.MergeContinuation)
                    {
                        var idx = previousParsed!.Value;
                        var prior = rows[idx];
                        rows[idx] = prior with { Description = prior.Description + " " + desc,
                            SourceLines = prior.SourceLines.Append(source).ToArray() };
                        rows.Add(new PreviewRow(page.Number, i+1, "Continuation", raw, null, null, desc, null, null,
                            ["Attached to preceding row by the optional continuation rule; verify manually."], [source]));
                        previousY = y;
                        continue;
                    }
                    rows.Add(new PreviewRow(page.Number, i+1, "Review", raw, null, null, desc, null, null,
                        ["Possible wrapped description. Check it or enable continuation merging."], [source]));
                    previousParsed = null;
                    continue;
                }

                if (!candidate)
                {
                    rows.Add(new PreviewRow(page.Number, i+1, "Ignored", raw, null, null, desc, null, null, [], [source]));
                    previousParsed = null;
                    continue;
                }

                var issues = new List<string>();
                if (!dateValid) issues.Add("Booking date missing or incompatible with the selected format.");
                if (desc.Length == 0) issues.Add("Description missing.");
                DateOnly? valueDate = null;
                if (config.Columns.Any(c => c.Field == "valueDate") && Cell("valueDate").Length > 0)
                {
                    if (TryDate(Cell("valueDate"), config.ValueDateFormat, config.Year, out var parsedValueDate))
                        valueDate = parsedValueDate;
                    else issues.Add("Value date is invalid or missing a required year.");
                }
                decimal? amount = null;
                if (config.Columns.Any(c => c.Field == "amount"))
                {
                    if (TryMoney(Cell("amount"), config.DecimalSeparator, config.Currency, out var a) && a != 0)
                        amount = a;
                    else issues.Add("Signed amount missing, zero, or invalid.");
                }
                else
                {
                    var debitText = Cell("debit");
                    var creditText = Cell("credit");
                    var debitOk = TryOptionalAmount(debitText, config, out var debit);
                    var creditOk = TryOptionalAmount(creditText, config, out var credit);
                    if (!debitOk || !creditOk || credit < 0 || (debit != 0 && credit != 0) || (debit == 0 && credit == 0))
                        issues.Add("Debit/credit columns are ambiguous, invalid, both populated, or both zero.");
                    else amount = credit - Math.Abs(debit);
                }
                decimal? balance = null;
                if (config.Columns.Any(c => c.Field == "balance"))
                {
                    if (TryMoney(Cell("balance"), config.DecimalSeparator, config.Currency, out var b))
                        balance = b;
                    else issues.Add("Running balance missing or invalid.");
                }
                var status = issues.Count == 0 ? "Parsed" : "Review";
                rows.Add(new PreviewRow(page.Number, i+1, status, raw, dateValid ? booking : null,
                    valueDate, desc, amount, balance, issues, [source]));
                previousParsed = status == "Parsed" ? rows.Count - 1 : null;
                previousY = y;
            }
        }

        // All arithmetic in decimal. Reconcile only successfully parsed rows; partial totals are
        // explicitly labelled if anything was unresolved. Never infer that a reconciliation proves completeness.
        if (seenExclusions.Count != excludes.Count) throw new InspectionException("An excluded source line is not present in the inspected document.");
        return PreviewReconciliation.Summarize(config.Bank, config.Currency, config.Order, rows,
            opening, closing, request.Pages.Count(p=>p.Words.Count==0), excludes.Count);
    }

    private static void Validate(StatementLayout config)
    {
        if (config.Bank is not ("Revolut" or "ActivoBank" or "Novo Banco" or "Other") ||
            !Currencies.Contains(config.Currency) || config.DecimalSeparator is not ("," or ".") ||
            !DateFormats.Contains(config.DateFormat) || !DateFormats.Contains(config.ValueDateFormat) ||
            config.Order is not ("ascending" or "descending") || config.Year is < 1900 or > 2100)
            throw new InspectionException("Invalid bank, currency, number/date format, statement year or row order.");
        if (config.Columns is null || config.Columns.Count is < 3 or > 12)
            throw new InspectionException("Map at least three, and no more than twelve, columns.");
        if (config.Columns.Any(c => c is null || !Fields.Contains(c.Field) || !double.IsFinite(c.From) ||
            !double.IsFinite(c.To) || c.From < 0 || c.To <= c.From || c.To > 10000))
            throw new InspectionException("Each column needs a valid field and a positive, non-empty X range in points.");
        var sorted = config.Columns.OrderBy(c=>c.From).ToArray();
        if (sorted.Zip(sorted.Skip(1)).Any(p => p.First.To > p.Second.From))
            throw new InspectionException("Column ranges overlap. Each word must belong to at most one column.");
        var mapped = config.Columns.Where(c=>c.Field!="ignore").Select(c=>c.Field).ToArray();
        if (mapped.Distinct().Count()!=mapped.Length || !mapped.Contains("bookingDate") || !mapped.Contains("description"))
            throw new InspectionException("Use each mapped field once, including booking date and description.");
        var signed = mapped.Contains("amount");
        var hasDebit = mapped.Contains("debit");
        var hasCredit = mapped.Contains("credit");
        if ((signed && (hasDebit || hasCredit)) || (!signed && !(hasDebit && hasCredit)))
            throw new InspectionException("Choose either a signed amount column or both debit and credit columns.");
        if ((config.DateFormat is "dm" or "dmy2" or "month-en-no-year" or "month-pt-no-year"
            || mapped.Contains("valueDate") && config.ValueDateFormat is "dm" or "dmy2" or "month-en-no-year" or "month-pt-no-year") && !config.Year.HasValue)
            throw new InspectionException("Enter a statement year for dates that omit the year.");
    }

    private static decimal? ParseOptionalBalance(string? text, StatementLayout config, string label)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (TryMoney(text, config.DecimalSeparator, config.Currency, out var amount)) return amount;
        throw new InspectionException($"{label} is not valid for the chosen decimal separator.");
    }
    private static bool TryOptionalAmount(string value, StatementLayout config, out decimal amount)
    {
        amount = 0;
        return string.IsNullOrWhiteSpace(value) || value.Trim() is "-" or "–" or "—"
            || TryMoney(value, config.DecimalSeparator, config.Currency, out amount);
    }

    public static bool TryMoney(string? input, string separator, string currency, out decimal result)
    {
        result = 0;
        if (string.IsNullOrWhiteSpace(input) || input.Length > 100 || separator is not ("," or ".")) return false;
        var s = input.Trim().Replace('−','-').Replace('\u00A0',' ').Replace('\u202F',' ');
        var currencySymbol = currency switch {"EUR"=>"€", "GBP"=>"£", "USD"=>"$", _=>""};
        // Accept at most one currency token outside the number, and an optional parenthesised negative.
        foreach (var token in new[] {currency, currencySymbol}.Where(t=>t.Length>0))
        {
            if (s.StartsWith(token, StringComparison.OrdinalIgnoreCase)) { s=s[token.Length..].Trim(); break; }
            if (s.EndsWith(token, StringComparison.OrdinalIgnoreCase)) { s=s[..^token.Length].Trim(); break; }
        }
        var parentheses = s.StartsWith('(') && s.EndsWith(')');
        if (parentheses) s="-"+s[1..^1].Trim();
        var dec = Regex.Escape(separator);
        var groupChar = separator=="," ? "." : ",";
        var group = Regex.Escape(groupChar);
        var pattern = $@"^[+-]?(?:[0-9]+|[0-9]{{1,3}}(?:{group}[0-9]{{3}})+|[0-9]{{1,3}}(?: [0-9]{{3}})+){dec}[0-9]{{2}}$";
        if (!Regex.IsMatch(s,pattern,RegexOptions.CultureInvariant)) return false;
        s=s.Replace(groupChar,"").Replace(" ","").Replace(separator,".");
        return decimal.TryParse(s,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out result)
            && Math.Abs(result) <= 1_000_000_000_000m;
    }

    public static bool TryDate(string? input, string format, int? year, out DateOnly result)
    {
        result=default;
        if (string.IsNullOrWhiteSpace(input) || input.Length > 100) return false;
        var s=Regex.Replace(input.Trim(), @"\s+", " ");
        if (format=="dmy") return DateOnly.TryParseExact(s,["d/M/yyyy","d-M-yyyy","d.M.yyyy"],CultureInfo.InvariantCulture,DateTimeStyles.None,out result);
        if (format=="iso") return DateOnly.TryParseExact(s,["yyyy-M-d","yyyy/M/d"],CultureInfo.InvariantCulture,DateTimeStyles.None,out result);
        if (format=="dmy2")
        {
            if (!year.HasValue) return false;
            var parts=Regex.Match(s,@"^(\d{1,2})[./-](\d{1,2})[./-](\d{2})$");
            if (!parts.Success) return false;
            int yy=int.Parse(parts.Groups[3].Value);
            var matched=Enumerable.Range(year.Value-1,3).Where(y=>y%100==yy).ToArray();
            if (matched.Length != 1) return false;
            return DateOnly.TryParseExact($"{matched[0]:0000}-{int.Parse(parts.Groups[2].Value):00}-{int.Parse(parts.Groups[1].Value):00}","yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out result);
        }
        if (format=="dm")
        {
            if (!year.HasValue) return false;
            return DateOnly.TryParseExact(s.Replace('-','/').Replace('.','/')+"/"+year.Value,
                "d/M/yyyy",CultureInfo.InvariantCulture,DateTimeStyles.None,out result);
        }
        if (format.StartsWith("month-",StringComparison.Ordinal))
        {
            var m=MonthDate().Match(s);
            if (!m.Success) return false;
            var missingYear=format.EndsWith("-no-year",StringComparison.Ordinal);
            if (missingYear != !m.Groups[3].Success || missingYear && !year.HasValue) return false;
            var lang=format.Contains("-pt",StringComparison.Ordinal) ? "pt-PT" : "en-GB";
            var monthNames=CultureInfo.GetCultureInfo(lang).DateTimeFormat.MonthNames;
            var abbr=CultureInfo.GetCultureInfo(lang).DateTimeFormat.AbbreviatedMonthNames;
            var monthText=m.Groups[2].Value.TrimEnd('.');
            var month=Array.FindIndex(monthNames,n=>n.Equals(monthText,StringComparison.OrdinalIgnoreCase))+1;
            if (month==0) month=Array.FindIndex(abbr,n=>n.TrimEnd('.').Equals(monthText,StringComparison.OrdinalIgnoreCase))+1;
            if (month==0) return false;
            return DateOnly.TryParseExact($"{(missingYear?year!.Value:int.Parse(m.Groups[3].Value)):0000}-{month:00}-{int.Parse(m.Groups[1].Value):00}",
                "yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out result);
        }
        return false;
    }

    [GeneratedRegex(@"^\s*(?:\d{1,4}[-/.]\d{1,2}|\d{1,2}\s+\p{L}{3,})",RegexOptions.CultureInvariant)]
    private static partial Regex DateShape();
    [GeneratedRegex(@"^(\d{1,2})\s+(\p{L}{3,}\.?)(?:\s+(\d{4}))?$",RegexOptions.CultureInvariant)]
    private static partial Regex MonthDate();
}
