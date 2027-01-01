using System.Globalization;

namespace FinLab.Core;

public sealed record CorrectMovementRequest(string? ReviewToken,int AccountIndex,int Page,int Line,DateOnly BookingDate,DateOnly? ValueDate,string Description,string Amount,string Balance,bool Confirmed);

/// <summary>Explicit correction of one existing candidate, never editing the source PDF or the committed ledger.</summary>
public static class StatementCorrection
{
    public const string CorrectionNote="Manually corrected against the source PDF. Review the corrected values and raw line before importing.";
    private static decimal Money(string? value)
    {
        if(!decimal.TryParse(value?.Replace(',','.'),NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var amount)||Math.Abs(amount)>1_000_000_000_000m||amount*100!=decimal.Truncate(amount*100))
            throw new InspectionException("Enter an exact signed EUR amount with at most two decimals, without a thousands separator.");
        return amount;
    }
    public static NovoBancoAccount Apply(NovoBancoAccount account,CorrectMovementRequest input)
    {
        var original=account.Result;var preview=original.Preview;
        if(!input.Confirmed||!original.CanCorrectRows||input.AccountIndex!=account.Index||original.PeriodStart is null||original.PeriodEnd is null||preview.PagesWithoutText!=0)
            throw new InspectionException("Correct a movement only after verifying its original statement and a complete account layout.");
        var rows=preview.Rows.ToList();var index=rows.FindIndex(r=>r.Page==input.Page&&r.Line==input.Line);
        if(index<0)throw new InspectionException("The selected source row no longer exists.");
        var row=rows[index];
        if(!(row.Status=="Review"&&(row.BookingDate.HasValue||row.ValueDate.HasValue||row.Amount.HasValue||row.BalanceAfter.HasValue)||row.Status=="Parsed"&&(row.RunningCheck=="Mismatch"||row.Issues.Contains(CorrectionNote))))
            throw new InspectionException("Only unresolved movement candidates or mismatched/corrected movement rows can be corrected.");
        bool mapped=original.OpeningSource=="USER VERIFIED";
        if(input.BookingDate<original.PeriodStart||input.BookingDate>original.PeriodEnd||(!mapped&&!input.ValueDate.HasValue)||input.ValueDate?.Year is <1900 or >2100||string.IsNullOrWhiteSpace(input.Description)||input.Description.Length>20_000||input.Description.Any(char.IsControl))
            throw new InspectionException("Check the dates against the statement period and enter a verified description.");
        var amount=Money(input.Amount);var balance=Money(input.Balance);
        if(amount==0)throw new InspectionException("A movement amount cannot be zero.");
        var prior=rows.Take(index).LastOrDefault(r=>r.Status=="Parsed");var next=rows.Skip(index+1).FirstOrDefault(r=>r.Status=="Parsed");
        if(prior?.BookingDate>input.BookingDate||next?.BookingDate<input.BookingDate)throw new InspectionException("This date does not fit the statement's chronological source order.");
        // Keep the original raw text, page/line and linked continuation references unchanged.
        rows[index]=row with{Status="Parsed",BookingDate=input.BookingDate,ValueDate=input.ValueDate,Description=input.Description.Trim(),Amount=amount,BalanceAfter=balance,Issues=[CorrectionNote],RunningCheck="Not checked",CanExclude=false};
        var totals=original.Totals;var debits=rows.Where(r=>r.Status=="Parsed").Sum(r=>Math.Max(0,-r.Amount!.Value));var credits=rows.Where(r=>r.Status=="Parsed").Sum(r=>Math.Max(0,r.Amount!.Value));
        bool matches=totals.PrintedDebits==debits&&totals.PrintedCredits==credits;
        var recalculated=PreviewReconciliation.Summarize(preview.Bank,preview.Currency,"ascending",rows,preview.Balance.Opening,preview.Balance.Closing,preview.PagesWithoutText,preview.ExcludedCount,
            ["One or more movement rows were manually corrected. Check every source row against the original PDF; correction does not change the PDF or any committed import."],forceMismatch:!matches);
        return account with{Result=original with{Preview=recalculated,Totals=totals with{Status=matches?"Matches":"Mismatch"},LastMovementBalance=rows.LastOrDefault(r=>r.Status=="Parsed")?.BalanceAfter}};
    }
}
