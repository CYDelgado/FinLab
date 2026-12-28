namespace FinLab.Core;

public sealed record PdfWord(string Text, double X, double Y, double Width, double Height);
public sealed record PdfLine(int Number, double Y, string Text, bool CandidateMovement, int WordCount);
public sealed record PageInspection(int Number, double Width, double Height, string TextStatus,
    int CharacterCount, IReadOnlyList<PdfWord> Words, IReadOnlyList<PdfLine> Lines, string ExtractionMethod = "native", string? ExtractionNote = null, double? OcrConfidence = null);
public sealed record PageLayout(int Number, double Width, double Height, string TextStatus,
    int WordCount, int LineCount, int CandidateRows, IReadOnlyList<LineLayout> Lines, string ExtractionMethod = "native", double? OcrConfidence = null);
public sealed record LineLayout(int Number, double Y, int WordCount, bool CandidateMovement,
    IReadOnlyList<WordLayout> Words);
public sealed record WordLayout(double X, double Y, double Width, double Height);
public sealed record LayoutReport(string Version, string BankHint, string DocumentHint,
    int PageCount, int PagesWithoutText, int CandidateRows, IReadOnlyList<PageLayout> Pages);
public sealed record InspectionReport(string Version, string Sha256, int ByteCount, string BankHint,
    string DocumentHint, int PageCount, int PagesWithoutText, int CandidateRows,
    IReadOnlyList<PageInspection> Pages, IReadOnlyList<string> Warnings, LayoutReport Layout);
public sealed record InspectionResponse(InspectionReport Report, bool PreviouslyInspected);

public sealed class InspectionException(string message) : Exception(message);
