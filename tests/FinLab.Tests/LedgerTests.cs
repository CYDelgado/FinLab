using FinLab.Api;
using FinLab.Core;
using Microsoft.Data.Sqlite;

namespace FinLab.Tests;

public sealed class LedgerTests
{
    private sealed class Sandbox:IDisposable
    {
        private readonly string _dir=Path.Combine(Path.GetTempPath(),"finlab-ledger-test-"+Guid.NewGuid());
        public string PathToDb=>Path.Combine(_dir,"ledger.db");
        public LedgerStore Store {get;}
        public Sandbox(){Store=new(PathToDb);}
        public void Dispose(){if(Directory.Exists(_dir))Directory.Delete(_dir,true);}
    }
    private static InspectionReport Fixture()
        =>new PdfInspector().Inspect(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"samples","novo-banco-integrated-demo.pdf")));
    private static NovoBancoDocumentPreview Preview(InspectionReport? report=null)
        =>new NovoBancoStatementParser().ParseDocument(new((report??Fixture()).Pages.Select(p=>new SourcePage(p.Number,p.Width,p.Height,p.Words)).ToArray()));
    private static string Hash(char c)=>new(c,64);

    [Fact]
    public void ReviewedAccountPersistsExactCentsAndSeparateSourceReferences()
    {
        using var sandbox=new Sandbox();
        var doc=Preview();
        var receipt=sandbox.Store.Import(Hash('a'),doc.Accounts[0],"Demo current");
        Assert.False(receipt.AlreadyImported);Assert.Equal(2,receipt.MovementCount);
        var reopened=new LedgerStore(sandbox.PathToDb);
        var account=Assert.Single(reopened.Accounts());Assert.Equal(2L,account.MovementCount);
        var detail=reopened.Detail(account.Id,0)!;
        var statement=Assert.Single(detail.Statements);
        Assert.Equal(24000L,statement.OpeningMinor);Assert.Equal(30000L,statement.ClosingMinor);
        Assert.Equal(1500L,statement.DebitMinor);Assert.Equal(7500L,statement.CreditMinor);
        Assert.Equal(new long[]{7500,-1500},detail.Movements.Select(r=>r.AmountMinor).ToArray());
        Assert.All(detail.Movements,m=>Assert.Equal(2,m.SourcePage));
        // Schema intentionally does not store raw PDF bytes, raw line text, or words.
        using var connection=new SqliteConnection("Data Source="+sandbox.PathToDb+";Pooling=False");
        connection.Open();using var cmd=connection.CreateCommand();
        cmd.CommandText="SELECT sql FROM sqlite_master WHERE name='ledger_movements'";
        var schema=Assert.IsType<string>(cmd.ExecuteScalar());
        Assert.DoesNotContain("raw_text",schema);Assert.DoesNotContain("pdf_bytes",schema);
    }

    [Fact]
    public void ExactReimportIsIdempotentAndCannotBeReassigned()
    {
        using var sandbox=new Sandbox();var account=Preview().Accounts[0];
        var first=sandbox.Store.Import(Hash('a'),account,"Demo current");
        var second=sandbox.Store.Import(Hash('a'),account,"demo current");
        Assert.True(second.AlreadyImported);Assert.Equal(first.ImportId,second.ImportId);
        Assert.Throws<InspectionException>(()=>sandbox.Store.Import(Hash('a'),account,"Different alias"));
        Assert.Equal(2L,Assert.Single(sandbox.Store.Accounts()).MovementCount);
    }

    [Fact]
    public void DifferentAccountsInSameDocumentStaySeparate()
    {
        using var sandbox=new Sandbox();var doc=Preview();
        sandbox.Store.Import(Hash('a'),doc.Accounts[0],"Demo current");
        Assert.Throws<InspectionException>(()=>sandbox.Store.Import(Hash('a'),doc.Accounts[1],"Demo current"));
        var receipt=sandbox.Store.Import(Hash('a'),doc.Accounts[1],"Demo savings");
        Assert.Equal(3,receipt.MovementCount);
        Assert.Equal(new long[]{2,3},sandbox.Store.Accounts().Select(a=>a.MovementCount).OrderBy(n=>n).ToArray());
    }

    [Fact]
    public void OverlapFromDifferentPdfIsBlockedWithoutPartialWrites()
    {
        using var sandbox=new Sandbox();var account=Preview().Accounts[0];
        sandbox.Store.Import(Hash('a'),account,"Demo current");
        Assert.Throws<InspectionException>(()=>sandbox.Store.Import(Hash('b'),account,"Demo current"));
        var detail=sandbox.Store.Detail(Assert.Single(sandbox.Store.Accounts()).Id,0)!;
        Assert.Single(detail.Statements);Assert.Equal(2,detail.Movements.Count);
    }

    [Fact]
    public void ReconciliationFailureDoesNotCreateAnAccountOrMovements()
    {
        using var sandbox=new Sandbox();var account=Preview().Accounts[0];var p=account.Result.Preview;
        var bad=account with{Result=account.Result with{Preview=p with{Balance=p.Balance with{Status="Mismatch"}}}};
        Assert.Throws<InspectionException>(()=>sandbox.Store.Import(Hash('a'),bad,"Demo"));
        Assert.Empty(sandbox.Store.Accounts());
    }

    [Fact]
    public void ClaimedMatchingStatusIsNotEnoughIfMovementArithmeticChanged()
    {
        using var sandbox=new Sandbox();var account=Preview().Accounts[0];var p=account.Result.Preview;
        var rows=p.Rows.Select(r=>r.Status=="Parsed"&&r.Amount<0?r with{Amount=r.Amount-1m}:r).ToArray();
        var bad=account with{Result=account.Result with{Preview=p with{Rows=rows}}};
        Assert.Throws<InspectionException>(()=>sandbox.Store.Import(Hash('a'),bad,"Demo"));
        Assert.Empty(sandbox.Store.Accounts());
    }

    private static NovoBancoAccount NextPeriod(NovoBancoAccount original,decimal delta)
    {
        var n=original.Result;var p=n.Preview;var start=n.PeriodEnd!.Value;var end=start.AddMonths(1);
        var rows=p.Rows.Select(r=>r.Status=="Parsed"?r with{
            BookingDate=r.BookingDate!.Value.AddMonths(1),ValueDate=r.ValueDate!.Value.AddMonths(1),BalanceAfter=r.BalanceAfter+delta
        }:r).ToArray();
        return original with{Result=n with{PeriodStart=start,PeriodEnd=end,LastMovementBalance=n.LastMovementBalance+delta,
            Preview=p with{Rows=rows,Balance=p.Balance with{Opening=p.Balance.Opening+delta,Closing=p.Balance.Closing+delta,
                CalculatedClosing=p.Balance.CalculatedClosing+delta}}}};
    }

    [Fact]
    public void AdjacentStatementsWithConnectedBalancesAreAllowed()
    {
        using var sandbox=new Sandbox();var account=Preview().Accounts[0];
        sandbox.Store.Import(Hash('a'),account,"Demo current");
        var next=NextPeriod(account,60m);
        sandbox.Store.Import(Hash('b'),next,"Demo current");
        Assert.Equal(4L,Assert.Single(sandbox.Store.Accounts()).MovementCount);
    }

    [Fact]
    public void AdjacentStatementsWithDisconnectedBalancesAreRejected()
    {
        using var sandbox=new Sandbox();var account=Preview().Accounts[0];
        sandbox.Store.Import(Hash('a'),account,"Demo current");
        Assert.Throws<InspectionException>(()=>sandbox.Store.Import(Hash('b'),NextPeriod(account,59m),"Demo current"));
        Assert.Equal(2L,Assert.Single(sandbox.Store.Accounts()).MovementCount);
    }

    [Fact]
    public void RemovingOneImportCascadesOnlyItsMovements()
    {
        using var sandbox=new Sandbox();var doc=Preview();
        var first=sandbox.Store.Import(Hash('a'),doc.Accounts[0],"Demo current");
        var second=sandbox.Store.Import(Hash('a'),doc.Accounts[1],"Demo savings");
        Assert.True(sandbox.Store.DeleteImport(first.ImportId));Assert.False(sandbox.Store.DeleteImport(first.ImportId));
        Assert.Empty(sandbox.Store.Detail(first.AccountId,0)!.Movements);
        Assert.Equal(3,sandbox.Store.Detail(second.AccountId,0)!.Movements.Count);
        Assert.False(sandbox.Store.Import(Hash('a'),doc.Accounts[0],"Demo current").AlreadyImported);
    }

    [Fact]
    public void CorrectedSourceRowRetainsRawTextAndRequiresFullReconciliation()
    {
        using var sandbox=new Sandbox();var report=Fixture();var doc=Preview(report);var account=doc.Accounts[0];var preview=account.Result.Preview;
        var target=preview.Rows.Single(r=>r.Status=="Parsed"&&r.Amount<0);Assert.True(account.Result.CanCorrectRows);
        var simulated=account with{Result=account.Result with{Preview=preview with{Rows=preview.Rows.Select(r=>r==target?r with{BookingDate=null,Status="Review"}:r).ToArray()}}};
        var session=new ReviewSession();session.Remember(report);var token=session.Publish(report.Sha256,doc with{Accounts=[simulated]});
        var request=new CorrectMovementRequest(token,account.Index,target.Page,target.Line,target.BookingDate!.Value,target.ValueDate,target.Description,"-15.00","225.00",true);
        var wrong=session.Correct(request with{Amount="-14.00"});Assert.Equal("Mismatch",wrong.Accounts[0].Result.Preview.Balance.Status);
        Assert.Throws<InspectionException>(()=>sandbox.Store.Import(report.Sha256,wrong.Accounts[0],"Demo"));
        Assert.Throws<InspectionException>(()=>session.Correct(request));
        var fixedDoc=session.Correct(request with{ReviewToken=wrong.ReviewToken});var corrected=fixedDoc.Accounts[0];
        Assert.Equal("Matches",corrected.Result.Preview.Balance.Status);Assert.Equal("Matches",corrected.Result.Totals.Status);
        var row=corrected.Result.Preview.Rows.Single(r=>r.Page==target.Page&&r.Line==target.Line);Assert.Equal(target.RawText,row.RawText);
        Assert.Equal(target.SourceLines,row.SourceLines);Assert.Contains(StatementCorrection.CorrectionNote,row.Issues);
        Assert.Equal(2,sandbox.Store.Import(report.Sha256,corrected,"Demo").MovementCount);
    }
    [Fact]
    public void ReviewTokenOnlyReferencesCurrentServerInspectionAndPreview()
    {
        var session=new ReviewSession();var report=Fixture();var doc=Preview(report);
        session.Remember(report);
        Assert.Throws<InspectionException>(()=>session.Source(Hash('a')));
        var token=session.Publish(report.Sha256,doc);
        Assert.Equal(doc.Accounts[0],session.Get(token,doc.Accounts[0].Index).Account);
        session.InvalidatePreview();
        Assert.Throws<InspectionException>(()=>session.Get(token,doc.Accounts[0].Index));
        var token2=session.Publish(report.Sha256,doc);
        session.Clear();
        Assert.Throws<InspectionException>(()=>session.Get(token2,doc.Accounts[0].Index));
    }
}
