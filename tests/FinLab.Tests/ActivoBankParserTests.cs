using FinLab.Api;
using FinLab.Core;

namespace FinLab.Tests;

public sealed class ActivoBankParserTests
{
    private static InspectionReport Fixture()=>new PdfInspector().Inspect(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"samples","activobank-combined-demo.pdf")));
    private static SourcePage[] Pages(InspectionReport? report=null)=>(report??Fixture()).Pages.Select(p=>new SourcePage(p.Number,p.Width,p.Height,p.Words)).ToArray();
    private static NovoBancoAccount Parse(IReadOnlyList<SourcePage>? pages=null)=>Assert.Single(new ActivoBankStatementParser().ParseDocument(pages??Pages()).Accounts);
    private sealed class Sandbox:IDisposable
    {
        private readonly string _dir=Path.Combine(Path.GetTempPath(),"finlab-activo-test-"+Guid.NewGuid());
        public LedgerStore Ledger{get;}
        public Sandbox(){Ledger=new(Path.Combine(_dir,"ledger.db"));}
        public void Dispose(){if(Directory.Exists(_dir))Directory.Delete(_dir,true);}
    }

    [Fact]
    public void TwoPageStatementUsesMonthDayAndNeverCountsCarryBalancesAsMovements()
    {
        var result=Parse().Result;var p=result.Preview;
        Assert.Equal("ActivoBank",p.Bank);
        Assert.Equal(new DateOnly(2025,7,6),result.PeriodStart);
        Assert.Equal(new DateOnly(2025,7,31),result.PeriodEnd);
        Assert.Equal(6,p.ParsedCount);Assert.Equal(0,p.ReviewCount);
        Assert.Equal(1420.37m,p.Balance.Opening);
        Assert.Equal(2706.02m,p.Balance.Closing);
        Assert.Equal(161.80m,p.Debits);Assert.Equal(1447.45m,p.Credits);
        Assert.Equal("Matches",p.Balance.Status);Assert.Equal(6,p.Balance.RunningChecks);
        Assert.Equal(0,p.Balance.RunningMismatches);
        Assert.Equal("Not printed",result.Totals.Status);
        Assert.Null(result.Totals.PrintedDebits);Assert.Null(result.Totals.PrintedCredits);
        Assert.Equal(2,p.Rows.Count(r=>r.Status=="Checkpoint"));
        Assert.Single(p.Rows.Where(r=>r.Status=="Opening"));
        Assert.Single(p.Rows.Where(r=>r.Status=="Closing"));
        var actual=p.Rows.Where(r=>r.Status=="Parsed").ToArray();
        Assert.Equal(new DateOnly(2025,7,6),actual[0].BookingDate);
        Assert.Equal(new DateOnly(2025,7,5),actual[0].ValueDate);
        Assert.Equal(1234.00m,actual[4].Amount);
        Assert.Equal(2,actual[4].Page);
    }

    [Fact]
    public void ImportWithoutPrintedTotalsRequiresFullReconciledCheckpointChain()
    {
        using var s=new Sandbox();var report=Fixture();var account=Parse(Pages(report));
        var receipt=s.Ledger.Import(report.Sha256,account,"Fictional ActivoBank");
        Assert.Equal(6,receipt.MovementCount);
        Assert.True(s.Ledger.Import(report.Sha256,account,"Fictional ActivoBank").AlreadyImported);
        var detail=s.Ledger.Detail(receipt.AccountId,0)!;
        Assert.Equal("ActivoBank",detail.Account.Bank);
        var statement=Assert.Single(detail.Statements);
        Assert.Equal(16180L,statement.DebitMinor);Assert.Equal(144745L,statement.CreditMinor);
        Assert.Equal(270602L,statement.ClosingMinor);Assert.Equal(6,detail.Movements.Count);
    }

    [Fact]
    public void AlteredPageCarryFailsEvenIfPreviewStatusIsClaimedMatching()
    {
        using var s=new Sandbox();var account=Parse();
        var p=account.Result.Preview;
        var bad=account with{Result=account.Result with{Preview=p with{Rows=p.Rows.Select(r=>r.Status=="Checkpoint"&&r.Description=="TRANSPORTE"?r with{BalanceAfter=r.BalanceAfter+0.01m}:r).ToArray()}}};
        Assert.Throws<InspectionException>(()=>s.Ledger.Import(new string('f',64),bad,"Refused"));
        Assert.Empty(s.Ledger.Accounts());
    }

    [Fact]
    public void TruncatedStatementCannotBeImported()
    {
        using var s=new Sandbox();var account=Parse(Pages().Take(1).ToArray());
        Assert.NotEqual("Matches",account.Result.Preview.Balance.Status);
        Assert.Throws<InspectionException>(()=>s.Ledger.Import(new string('e',64),account,"Refused"));
    }

    [Fact]
    public void MismatchingTransportIsDetectedFromExtraction()
    {
        var pages=Pages();var second=pages[1];
        var words=second.Words;
        var transport=words.First(w=>w.Text=="TRANSPORTE");
        double y=transport.Y+transport.Height/2;
        var changed=words.Select(w=>Math.Abs(w.Y+w.Height/2-y)<=3&&w.Text.Contains("523.00",StringComparison.Ordinal)
            ?w with{Text=w.Text.Replace("523.00","523.01")}:w).ToArray();
        Assert.False(words.Select(w=>w.Text).SequenceEqual(changed.Select(w=>w.Text)));
        pages[1]=second with{Words=changed};
        var result=Parse(pages).Result.Preview;
        Assert.Equal("Mismatch",result.Balance.Status);
        Assert.Contains(result.Rows,r=>r.Status=="Review"&&r.Issues.Any(i=>i.Contains("Checkpoint")));
    }

    [Fact]
    public void DateResolutionWorksAcrossNewYearAndRejectsOutOfPeriodDates()
    {
        var start=new DateOnly(2025,12,29);var end=new DateOnly(2026,1,31);
        Assert.Equal(new DateOnly(2025,12,31),ActivoBankStatementParser.ResolveBookingDate("12.31",start,end));
        Assert.Equal(new DateOnly(2026,1,3),ActivoBankStatementParser.ResolveBookingDate("01.03",start,end));
        Assert.Equal(new DateOnly(2025,12,31),ActivoBankStatementParser.ResolveValueDate("12.31",new DateOnly(2026,1,3)));
        Assert.Null(ActivoBankStatementParser.ResolveBookingDate("03.01",start,end));
        Assert.Null(ActivoBankStatementParser.ResolveBookingDate("31.12",start,end));
    }

    private static SourcePage[] WithFragments(bool suspicious=false)
    {
        var pages=Pages();var second=pages[1];
        var words=second.Words.ToList();
        foreach(var (date,i) in new[]{("07.15",0),("07.21",1)})
        {
            var anchor=words.First(w=>w.Text==date);
            // Put a short, independent fictional line halfway between the printed rows.
            var y=anchor.Y+anchor.Height/2-7.5-2;
            words.Add(new PdfWord("reference",65,y,20,4));
            words.Add(new PdfWord("4831",125,y,19,4));
            words.Add(new PdfWord(suspicious&&i==0?"14.82":"8426-219",164,y,35,4));
        }
        pages[1]=second with{Words=words};return pages;
    }

    [Fact]
    public void TextFragmentsRequireExplicitConfirmationAndCanBeRestored()
    {
        var parser=new ActivoBankStatementParser();var pages=WithFragments();
        var before=Assert.Single(parser.ParseDocument(pages).Accounts);
        var fragments=before.Result.Preview.Rows.Where(r=>r.CanExclude).ToArray();
        Assert.Equal(2,fragments.Length);Assert.All(fragments,r=>Assert.Equal("Review",r.Status));
        // Verify the exact JSON contract consumed by the row action.
        var webJson=new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        Assert.All(fragments,r=>Assert.True(System.Text.Json.JsonSerializer.SerializeToElement(r,webJson).GetProperty("canExclude").GetBoolean()));
        Assert.All(before.Result.Preview.Rows.Where(r=>r.Status is "Parsed" or "Checkpoint"),r=>
            Assert.False(System.Text.Json.JsonSerializer.SerializeToElement(r,webJson).GetProperty("canExclude").GetBoolean()));
        Assert.Equal(2,before.Result.Preview.ReviewCount);Assert.Equal("Incomplete",before.Result.Preview.Balance.Status);
        var refs=fragments.Select(r=>new SourceLineRef(r.Page,r.Line)).ToArray();
        var one=Assert.Single(parser.ParseDocument(pages,excludedLines:refs.Take(1).ToArray()).Accounts);
        Assert.Equal(1,one.Result.Preview.ExcludedCount);Assert.Equal(1,one.Result.Preview.ReviewCount);
        var after=Assert.Single(parser.ParseDocument(pages,excludedLines:refs).Accounts);
        Assert.Equal(0,after.Result.Preview.ReviewCount);Assert.Equal("Matches",after.Result.Preview.Balance.Status);
        Assert.Equal(2,after.Result.Preview.ExcludedCount);Assert.Equal(6,after.Result.Preview.ParsedCount);
        Assert.Equal(before.Result.Preview.Debits,after.Result.Preview.Debits);Assert.Equal(before.Result.Preview.Credits,after.Result.Preview.Credits);
        Assert.All(after.Result.Preview.Rows.Where(r=>r.Status=="Excluded"),r=>{
            Assert.True(r.CanExclude);Assert.Null(r.Amount);Assert.Null(r.BalanceAfter);Assert.Contains("8426-219",r.RawText);
        });
        using var s=new Sandbox();
        Assert.Equal(6,s.Ledger.Import(new string('a',64),after,"Fictional fragment review").MovementCount);
        // Restore by republishing with no exclusions.
        Assert.Equal(2,Assert.Single(parser.ParseDocument(pages).Accounts).Result.Preview.ReviewCount);
    }

    [Fact]
    public void TransactionsAndCheckpointsCannotBeExcludedEvenByDirectRequest()
    {
        var parser=new ActivoBankStatementParser();var pages=WithFragments();
        var p=Assert.Single(parser.ParseDocument(pages).Accounts).Result.Preview;
        var movement=p.Rows.First(r=>r.Status=="Parsed");
        var checkpoint=p.Rows.First(r=>r.Status=="Checkpoint");
        foreach(var row in new[]{movement,checkpoint})
            Assert.Throws<InspectionException>(()=>parser.ParseDocument(pages,excludedLines:[new SourceLineRef(row.Page,row.Line)]));
    }

    [Fact]
    public void PossibleDatesAndMoneyRemainBlockedEvenOutsideFinancialColumns()
    {
        Assert.True(ActivoBankStatementParser.IsNonMovementFragmentText("reference 4831 8426-219"));
        Assert.False(ActivoBankStatementParser.IsNonMovementFragmentText("reference 07.15"));
        Assert.False(ActivoBankStatementParser.IsNonMovementFragmentText("reference 14,82"));
        Assert.False(ActivoBankStatementParser.IsNonMovementFragmentText("reference SALDO FINAL"));
        var parser=new ActivoBankStatementParser();var pages=WithFragments(suspicious:true);
        var p=Assert.Single(parser.ParseDocument(pages).Accounts).Result.Preview;
        var suspicious=Assert.Single(p.Rows.Where(r=>r.RawText.Contains("reference")&&r.RawText.Contains("14.82")));
        Assert.Equal("Review",suspicious.Status);Assert.False(suspicious.CanExclude);
        Assert.Throws<InspectionException>(()=>parser.ParseDocument(pages,excludedLines:[new SourceLineRef(suspicious.Page,suspicious.Line)]));
    }
}
