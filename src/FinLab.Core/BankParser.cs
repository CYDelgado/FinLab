namespace FinLab.Core;

// Extension point for v0.1.2. No implementations are registered until real local layouts are verified.
public interface IBankStatementParser
{
    string BankCode { get; }
    bool CanParse(InspectionReport document);
    StatementParseResult Parse(InspectionReport document);
}
public sealed record StatementMovement(DateOnly BookingDate, DateOnly? ValueDate, string Description,
    decimal SignedAmount, string Currency, decimal? BalanceAfter, int SourcePage, int SourceLine);
public sealed record StatementParseResult(string BankCode, string Currency, decimal? OpeningBalance,
    decimal? ClosingBalance, IReadOnlyList<StatementMovement> Movements, IReadOnlyList<string> Warnings);
