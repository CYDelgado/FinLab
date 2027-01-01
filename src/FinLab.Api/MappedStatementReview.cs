using FinLab.Core;

namespace FinLab.Api;

public sealed record MappedReviewRequest(string SourceHash,StatementLayout Layout,DateOnly? PeriodStart,DateOnly? PeriodEnd,
    string? PrintedDebits,string? PrintedCredits,IReadOnlyList<SourceLineRef>? ExcludedLines=null);

public static class MappedStatementReview
{
    public static NovoBancoDocumentPreview Build(MappedReviewRequest input,IReadOnlyList<SourcePage> pages,ConfigurableStatementParser parser,CancellationToken ct=default)
    {
        if(input.Layout is null||input.Layout.Currency!="EUR"||input.Layout.Bank is not ("Revolut" or "ActivoBank" or "Novo Banco" or "Other"))
            throw new InspectionException("Choose a supported EUR statement layout.");
        if(input.PeriodStart is null||input.PeriodEnd is null||input.PeriodStart>input.PeriodEnd||
           input.PeriodStart.Value.Year<1900||input.PeriodEnd.Value.Year>2100)
            throw new InspectionException("Enter the statement period exactly as printed.");
        if(!ConfigurableStatementParser.TryMoney(input.PrintedDebits,input.Layout.DecimalSeparator,"EUR",out var debits)||debits<0||
           !ConfigurableStatementParser.TryMoney(input.PrintedCredits,input.Layout.DecimalSeparator,"EUR",out var credits)||credits<0)
            throw new InspectionException("Enter independently verified total debits and credits as positive amounts or zero.");
        var preview=parser.Parse(new(input.Layout,pages,input.ExcludedLines),ct);
        // The existing preview renders original source order. The ledger requires chronological rows.
        if(input.Layout.Order=="descending")preview=preview with{Rows=preview.Rows.Reverse().ToArray()};
        var totals=new NovoBancoTotals(debits,credits,debits==preview.Debits&&credits==preview.Credits?"Matches":"Mismatch");
        var result=new NovoBancoPreview(preview,input.PeriodStart,input.PeriodEnd,input.Layout.Year,
            "USER VERIFIED","USER VERIFIED",totals,[],preview.Rows.LastOrDefault(r=>r.Status=="Parsed")?.BalanceAfter,preview.PagesWithoutText==0&&preview.Balance.Opening.HasValue&&preview.Balance.Closing.HasValue);
        return new([new NovoBancoAccount(1,"Mapped statement",result)],
            ["Manually mapped statement: verify all source lines, period, opening/closing balances and independent debit/credit totals. Each movement must have a checked running balance for import."]);
    }
}
