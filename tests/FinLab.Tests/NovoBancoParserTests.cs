using FinLab.Core;

namespace FinLab.Tests;

public sealed class NovoBancoParserTests
{
    private static SourcePage[] Extract(string name="novo-banco-format-demo.pdf")
    {
        var report=new PdfInspector().Inspect(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"samples",name)));
        return report.Pages.Select(p=>new SourcePage(p.Number,p.Width,p.Height,p.Words)).ToArray();
    }
    private static NovoBancoPreview Parse(SourcePage[]? pages=null,int? year=null,string? opening=null,string? closing=null,IReadOnlyList<SourceLineRef>? excluded=null)
        =>new NovoBancoStatementParser().Parse(new(pages??Extract(),year,opening,closing,excluded));

    [Fact]
    public void AutomaticLayoutSkipsCoverAndReconcilesTotals()
    {
        var result=Parse();
        var p=result.Preview;
        Assert.Equal(4,p.ParsedCount);
        Assert.Equal(0,p.ReviewCount);
        Assert.Equal(1,p.ContinuationCount);
        Assert.Equal(53.25m,p.Debits);
        Assert.Equal(90m,p.Credits);
        Assert.Equal(36.75m,p.Net);
        Assert.Equal(320m,p.Balance.Opening);
        Assert.Equal(356.75m,p.Balance.Closing);
        Assert.Equal(356.75m,p.Balance.CalculatedClosing);
        Assert.Equal("Matches",p.Balance.Status);
        Assert.Equal(4,p.Balance.RunningChecks);
        Assert.Equal(0,p.Balance.RunningMismatches);
        Assert.Equal("Matches",result.Totals.Status);
        Assert.Equal(53.25m,result.Totals.PrintedDebits);
        Assert.Equal(90m,result.Totals.PrintedCredits);
        Assert.Equal("SALDO ANTERIOR",result.OpeningSource);
        Assert.Equal("SALDO CONTABILÍSTICO",result.ClosingSource);
        Assert.Equal(new DateOnly(2025,2,1),result.PeriodStart);
        Assert.Equal(new DateOnly(2025,2,28),result.PeriodEnd);
        Assert.Equal("Before movements / skipped",result.PageLayouts[0].Status);
        Assert.All(result.PageLayouts.Skip(1),page=>Assert.Equal(6,page.Columns.Count));
        Assert.DoesNotContain(p.Rows,row=>row.Page==1&&row.Status=="Parsed");
        var first=p.Rows.First(row=>row.Status=="Parsed");
        Assert.Equal(new DateOnly(2025,2,3),first.BookingDate);
        Assert.Equal(-12.4m,first.Amount);
        Assert.Contains("complementar",first.Description);
        Assert.Equal(2,first.SourceLines.Count);
        Assert.Contains(p.Rows,row=>row.Status=="Totals");
        Assert.Contains(p.Rows,row=>row.Status=="Closing");
        Assert.Equal(2,p.Rows.Count(row=>row.Issues.Contains("Informational balance; not a banking movement.")));
    }

    // Independently invented fixture data: simulate text sharing the date
    // baseline in the booking-date column without using a real statement.
    private static SourcePage[] AddBookingPrefix(string prefix)
    {
        var pages=Extract();
        var last=pages[^1];
        var date=last.Words.Where(w=>w.Text=="10.02.25").OrderBy(w=>w.X).First();
        pages[^1]=last with{Words=last.Words.Append(new PdfWord(prefix,8,date.Y,18,date.Height)).ToArray()};
        return pages;
    }

    [Fact]
    public void BookingDateWithAlphabeticPrefixReconcilesAndRetainsRawText()
    {
        var pages=AddBookingPrefix("Loja");
        var result=new NovoBancoStatementParser().ParseDocument(new(pages));
        var account=Assert.Single(result.Accounts).Result;
        Assert.Equal(4,account.Preview.ParsedCount);
        Assert.Equal(0,account.Preview.ReviewCount);
        Assert.Equal("Matches",account.Preview.Balance.Status);
        Assert.Equal("Matches",account.Totals.Status);
        var row=Assert.Single(account.Preview.Rows.Where(r=>r.Status=="Parsed"&&r.Description.Contains("Pagamento fictício C")));
        Assert.Equal(new DateOnly(2025,2,10),row.BookingDate);
        Assert.Contains("Loja",row.RawText);
        Assert.Contains(row.Issues,i=>i.StartsWith("Booking date recovered",StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("-",false)]
    [InlineData("–",false)]
    [InlineData("—",false)]
    [InlineData("−",false)]
    [InlineData("-",true)]
    public void SingleDashBeforeBookingDatePreservesMovementAndFollowingBalances(string glyph,bool attached)
    {
        var original=Parse();
        var pages=Extract();var page=pages[1];
        var word=page.Words.Where(w=>w.Text=="03.02.25").OrderBy(w=>w.X).First();
        pages[1]=page with{Words=attached?page.Words.Select(w=>w==word?w with{Text=glyph+w.Text}:w).ToArray():
            page.Words.Append(new PdfWord(glyph,8,word.Y,18,word.Height)).ToArray()};
        var result=Parse(pages);var p=result.Preview;
        Assert.Equal(4,p.ParsedCount);Assert.Equal(0,p.ReviewCount);Assert.Equal(0,p.ExcludedCount);
        Assert.Equal(original.Preview.Debits,p.Debits);Assert.Equal(original.Preview.Credits,p.Credits);
        Assert.Equal(original.Preview.Balance.Closing,p.Balance.CalculatedClosing);
        Assert.Equal("Matches",p.Balance.Status);Assert.Equal("Matches",result.Totals.Status);
        Assert.Equal(4,p.Balance.RunningChecks);Assert.Equal(0,p.Balance.RunningMismatches);
        var before=original.Preview.Rows.First(r=>r.Status=="Parsed");
        var recovered=p.Rows.First(r=>r.Status=="Parsed");
        Assert.Equal(before.BookingDate,recovered.BookingDate);Assert.Equal(before.ValueDate,recovered.ValueDate);
        Assert.Equal(before.Description,recovered.Description);Assert.Equal(before.Amount,recovered.Amount);
        Assert.Equal(before.BalanceAfter,recovered.BalanceAfter);Assert.Equal(before.SourceLines.Count,recovered.SourceLines.Count);
        Assert.Contains(glyph,recovered.RawText);Assert.Contains(recovered.Issues,i=>i.StartsWith("Booking date recovered",StringComparison.Ordinal));
        Assert.All(p.Rows.Where(r=>r.Status=="Parsed"),r=>Assert.Equal("Matches",r.RunningCheck));
    }

    [Fact]
    public void DashRecoveryDoesNotBypassPrintedStatementPeriod()
    {
        var pages=Extract();var page=pages[1];
        var word=page.Words.Where(w=>w.Text=="03.02.25").OrderBy(w=>w.X).First();
        pages[1]=page with{Words=page.Words.Select(w=>w==word?w with{Text="- 01.03.25"}:w).ToArray()};
        var result=Parse(pages);var row=Assert.Single(result.Preview.Rows.Where(r=>r.Status=="Review"));
        Assert.Equal(new DateOnly(2025,3,1),row.BookingDate);
        Assert.Contains(row.Issues,i=>i.Contains("outside the printed statement period"));
        Assert.NotEqual("Matches",result.Preview.Balance.Status);Assert.NotEqual("Matches",result.Totals.Status);
    }

    [Theory]
    [InlineData("11.02.25")]
    [InlineData("ABC123")]
    [InlineData("12,40")]
    [InlineData("--")]
    [InlineData("- 11.02.25")]
    [InlineData("- 12,40")]
    [InlineData("+")]
    public void BookingDateWithNumericOrAmbiguousPrefixRemainsUnresolved(string prefix)
    {
        var result=Parse(AddBookingPrefix(prefix));
        Assert.Equal(3,result.Preview.ParsedCount);
        var row=Assert.Single(result.Preview.Rows.Where(r=>r.Status=="Review"));
        Assert.Null(row.BookingDate);
        Assert.NotEqual("Matches",result.Preview.Balance.Status);
        Assert.NotEqual("Matches",result.Totals.Status);
    }

    [Fact]
    public void IntegratedStatementKeepsAccountsOnSamePageSeparate()
    {
        var pages=Extract("novo-banco-integrated-demo.pdf");
        var doc=new NovoBancoStatementParser().ParseDocument(new(pages));
        Assert.Equal(2,doc.Accounts.Count);
        var current=doc.Accounts[0];
        var savings=doc.Accounts[1];
        Assert.Equal("Current account 1",current.Label);
        Assert.Equal("Savings account 2",savings.Label);
        Assert.Equal(2,current.Result.Preview.ParsedCount);
        Assert.Equal(3,savings.Result.Preview.ParsedCount);
        Assert.Equal("Matches",current.Result.Preview.Balance.Status);
        Assert.Equal("Matches",savings.Result.Preview.Balance.Status);
        Assert.Equal("Matches",current.Result.Totals.Status);
        Assert.Equal("Matches",savings.Result.Totals.Status);
        Assert.Equal(240m,current.Result.Preview.Balance.Opening);
        Assert.Equal(300m,current.Result.Preview.Balance.Closing);
        Assert.Equal(50m,savings.Result.Preview.Balance.Opening);
        Assert.Equal(67.25m,savings.Result.Preview.Balance.Closing);
        var left=current.Result.Preview.Rows.Where(r=>r.Page==2).Select(r=>r.Line).ToHashSet();
        var right=savings.Result.Preview.Rows.Where(r=>r.Page==2).Select(r=>r.Line).ToArray();
        Assert.NotEmpty(right);
        Assert.Empty(left.Intersect(right));
        Assert.Contains(savings.Result.Preview.Rows,r=>r.Page==3&&r.Status=="Parsed");
        Assert.Equal(1,savings.Result.Preview.ContinuationCount);
    }

    [Fact]
    public void ExcludedMovementAffectsOnlyItsOwnAccount()
    {
        var pages=Extract("novo-banco-integrated-demo.pdf");
        var parser=new NovoBancoStatementParser();
        var initial=parser.ParseDocument(new(pages));
        var target=initial.Accounts[1].Result.Preview.Rows.First(r=>r.Status=="Parsed");
        var doc=parser.ParseDocument(new(pages,ExcludedLines:[new SourceLineRef(target.Page,target.Line)]));
        Assert.Equal("Matches",doc.Accounts[0].Result.Preview.Balance.Status);
        Assert.Equal("Mismatch",doc.Accounts[1].Result.Preview.Balance.Status);
        Assert.Equal(1,doc.Accounts[1].Result.Preview.ExcludedCount);
    }

    [Fact]
    public void AManualBalanceCannotBeAppliedToAllIntegratedAccounts()
    {
        var parser=new NovoBancoStatementParser();
        Assert.Throws<InspectionException>(()=>parser.ParseDocument(new(Extract("novo-banco-integrated-demo.pdf"),OpeningBalance:"240,00")));
    }

    [Fact]
    public void SingleAccountDocumentRemainsCompatible()
    {
        var doc=new NovoBancoStatementParser().ParseDocument(new(Extract()));
        var account=Assert.Single(doc.Accounts);
        Assert.Equal(4,account.Result.Preview.ParsedCount);
        Assert.Equal("Matches",account.Result.Preview.Balance.Status);
    }

    [Fact]
    public void WrongOrIncompleteHeaderDoesNotInventMovements()
    {
        var result=Parse(Extract("novo-banco-demo.pdf"));
        Assert.Equal(0,result.Preview.ParsedCount);
        Assert.Equal("Incomplete",result.Preview.Balance.Status);
    }

    [Fact]
    public void MissingPrintedTotalsBlocksReviewedExport()
    {
        var pages=Extract();
        var last=pages[^1];
        // Remove the printed TOTAL label (not ordinary movement data).
        pages[^1]=last with{Words=last.Words.Where(w=>w.Text!="TOTAL").ToArray()};
        var result=Parse(pages);
        Assert.Equal("Not found",result.Totals.Status);
        Assert.NotEqual("Matches",result.Preview.Balance.Status);
    }

    [Fact]
    public void PrintedTotalsMismatchOverridesMatchingFinalBalance()
    {
        var pages=Extract();
        var last=pages[^1];
        pages[^1]=last with{Words=last.Words.Select(w=>w.Text=="53,25"?w with{Text="54,25"}:w).ToArray()};
        var r=Parse(pages);
        Assert.Equal("Mismatch",r.Totals.Status);
        Assert.Equal("Mismatch",r.Preview.Balance.Status);
    }

    [Fact]
    public void MissingHeaderOnSecondMovementPageDoesNotReusePreviousColumns()
    {
        var pages=Extract();
        var last=pages[^1];
        pages[^1]=last with{Words=last.Words.Where(w=>w.Text!="Descritivo").ToArray()};
        var r=Parse(pages);
        Assert.Equal(2,r.Preview.ParsedCount);
        Assert.NotEqual("Matches",r.Preview.Balance.Status);
        Assert.Contains(r.PageLayouts,p=>p.Status=="Header missing / review");
    }

    [Fact]
    public void ExcludedTransactionCannotHideTotalsMismatch()
    {
        var first=Parse().Preview.Rows.First(r=>r.Status=="Parsed");
        var r=Parse(excluded:[new SourceLineRef(first.Page,first.Line)]);
        Assert.Equal(3,r.Preview.ParsedCount);
        Assert.Equal(1,r.Preview.ExcludedCount);
        Assert.Equal("Mismatch",r.Preview.Balance.Status);
    }

    [Fact]
    public void ManualClosingCannotOverridePrintedAccountingBalance()
    {
        var r=Parse(closing:"999,00");
        Assert.Equal(356.75m,r.Preview.Balance.Closing);
        Assert.Equal("Mismatch",r.Preview.Balance.Status);
    }

    [Fact]
    public void RejectsYearConflictingWithPrintedPeriod() =>
        Assert.Throws<InspectionException>(()=>Parse(year:2026));

    [Theory]
    [InlineData("31.12.24",2025,2024,12,31)]
    [InlineData("01.01.25",2025,2025,1,1)]
    [InlineData("31.12.99",2000,1999,12,31)]
    public void TwoDigitYearResolvesOnlyAgainstAnchor(string text,int anchor,int expectedYear,int m,int d)
    {
        Assert.True(ConfigurableStatementParser.TryDate(text,"dmy2",anchor,out var date));
        Assert.Equal(new DateOnly(expectedYear,m,d),date);
    }
    [Theory]
    [InlineData("31.12.24",null)]
    [InlineData("31.12.10",2025)]
    [InlineData("31.02.25",2025)]
    public void AmbiguousOrInvalidTwoDigitYearRejected(string text,int? anchor)=>
        Assert.False(ConfigurableStatementParser.TryDate(text,"dmy2",anchor,out _));
}
