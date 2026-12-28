using FinLab.Api;
using FinLab.Core;
using Microsoft.Data.Sqlite;

namespace FinLab.Tests;

public sealed class TransferTests
{
    private sealed class Sandbox:IDisposable
    {
        private readonly string _dir=Path.Combine(Path.GetTempPath(),"finlab-transfer-test-"+Guid.NewGuid());
        public string Db=>Path.Combine(_dir,"ledger.db");
        public LedgerStore Ledger {get;}
        public TransferStore Transfers {get;}
        public NovoBancoDocumentPreview Preview {get;}
        public LedgerImportReceipt Current {get;}
        public LedgerImportReceipt Savings {get;}
        public Sandbox()
        {
            Ledger=new(Db);Transfers=new(Ledger);
            var report=new PdfInspector().Inspect(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"samples","novo-banco-transfers-demo.pdf")));
            Preview=new NovoBancoStatementParser().ParseDocument(new(report.Pages.Select(p=>new SourcePage(p.Number,p.Width,p.Height,p.Words)).ToArray()));
            Assert.Equal(2,Preview.Accounts.Count);
            Current=Ledger.Import(new string('a',64),Preview.Accounts[0],"Fictional current");
            Savings=Ledger.Import(new string('a',64),Preview.Accounts[1],"Fictional savings");
        }
        public TransferCandidate Forty=>Transfers.Overview().Suggestions.Single(p=>p.Credit.AmountMinor==4000);
        public void Dispose(){if(Directory.Exists(_dir))Directory.Delete(_dir,true);}
    }
    private static ConfirmTransferRequest Request(TransferCandidate p,int days=3,bool confirmed=true)
        =>new(new(p.Debit.ImportId,p.Debit.Sequence),new(p.Credit.ImportId,p.Credit.Sequence),days,confirmed);

    [Fact]
    public void FictionalStatementProducesTwoOppositeExactCentPairsAndDateWindow()
    {
        using var s=new Sandbox();
        Assert.Equal(3,s.Current.MovementCount);Assert.Equal(3,s.Savings.MovementCount);
        var overview=s.Transfers.Overview();
        Assert.Equal(2,overview.Suggestions.Count);
        Assert.Equal(new long[]{2500,4000},overview.Suggestions.Select(p=>p.Credit.AmountMinor).OrderBy(n=>n).ToArray());
        Assert.All(overview.Suggestions,p=>{
            Assert.Equal(1,p.GapDays);
            Assert.Equal(-p.Debit.AmountMinor,p.Credit.AmountMinor);
            Assert.NotEqual(p.Debit.AccountId,p.Credit.AccountId);
            Assert.Equal(1L,p.DebitOptions);Assert.Equal(1L,p.CreditOptions);
        });
        Assert.Empty(s.Transfers.Overview(0).Suggestions);
        Assert.Equal(2,s.Transfers.Overview(1).Suggestions.Count);
        Assert.Throws<InspectionException>(()=>s.Transfers.Overview(8));
    }

    [Fact]
    public void ConfirmationPersistsLinksCountsOnceAndPreservesOriginalRows()
    {
        using var s=new Sandbox();
        var p=s.Forty;
        var before=s.Ledger.Detail(s.Current.AccountId,0)!.Movements;
        var receipt=s.Transfers.Confirm(Request(p));
        Assert.False(receipt.AlreadyConfirmed);
        var reopened=new LedgerStore(s.Db);
        var transfers=new TransferStore(reopened);
        var overview=transfers.Overview(0);
        Assert.Equal(1L,overview.ConfirmedCount);Assert.Equal("4000",overview.ConfirmedMinor);
        Assert.Equal(receipt.Id,Assert.Single(overview.Confirmed).Id);
        Assert.Single(transfers.Overview().Suggestions);
        var after=reopened.Detail(s.Current.AccountId,0)!.Movements;
        Assert.Equal(before.ToArray(),after.Select(m=>m with{TransferPairId=null}).ToArray());
        Assert.Equal(receipt.Id,after.Single(m=>m.Sequence==p.Debit.Sequence).TransferPairId);
        Assert.Equal(receipt.Id,reopened.Detail(s.Savings.AccountId,0)!.Movements.Single(m=>m.Sequence==p.Credit.Sequence).TransferPairId);
        var retry=transfers.Confirm(Request(p,0));Assert.True(retry.AlreadyConfirmed);Assert.Equal(receipt.Id,retry.Id);
        var duplicate=reopened.Import(new string('a',64),s.Preview.Accounts[0],"Fictional current");
        Assert.True(duplicate.AlreadyImported);
    }

    [Fact]
    public void ExplicitConfirmationAndValidationRejectInvalidLinks()
    {
        using var s=new Sandbox();var p=s.Forty;
        Assert.Throws<InspectionException>(()=>s.Transfers.Confirm(Request(p,confirmed:false)));
        Assert.Throws<InspectionException>(()=>s.Transfers.Confirm(Request(p,0)));
        Assert.Throws<InspectionException>(()=>s.Transfers.Confirm(Request(p) with{Debit=new(p.Credit.ImportId,p.Credit.Sequence),Credit=new(p.Debit.ImportId,p.Debit.Sequence)}));
        Assert.Throws<InspectionException>(()=>s.Transfers.Confirm(Request(p) with{Credit=new(Guid.NewGuid().ToString("N"),1)}));
        Assert.Throws<InspectionException>(()=>s.Transfers.Confirm(Request(p) with{Credit=new(s.Current.ImportId,3)}));
        Assert.Empty(s.Transfers.Overview().Confirmed);
    }

    [Fact]
    public void UndoRestoresSuggestionWithoutDeletingMovements()
    {
        using var s=new Sandbox();var receipt=s.Transfers.Confirm(Request(s.Forty));
        Assert.True(s.Transfers.Undo(receipt.Id));
        Assert.False(s.Transfers.Undo(receipt.Id));
        var overview=s.Transfers.Overview();Assert.Equal(2,overview.Suggestions.Count);Assert.Equal("0",overview.ConfirmedMinor);
        foreach(var account in s.Ledger.Accounts())
        {
            var rows=s.Ledger.Detail(account.Id,0)!.Movements;
            Assert.Equal(3,rows.Count);Assert.All(rows,m=>Assert.Null(m.TransferPairId));
        }
    }

    [Fact]
    public void RemovingStatementCascadesOnlyLinksAndItsOwnRows()
    {
        using var s=new Sandbox();
        foreach(var p in s.Transfers.Overview().Suggestions)s.Transfers.Confirm(Request(p));
        Assert.Equal("6500",s.Transfers.Overview().ConfirmedMinor);
        Assert.True(s.Ledger.DeleteImport(s.Savings.ImportId));
        Assert.Empty(s.Transfers.Overview().Confirmed);Assert.Empty(s.Transfers.Overview().Suggestions);
        var rows=s.Ledger.Detail(s.Current.AccountId,0)!.Movements;
        Assert.Equal(3,rows.Count);Assert.All(rows,m=>Assert.Null(m.TransferPairId));
    }

    [Fact]
    public void AmbiguousAlternativesAreFlaggedAndCannotReuseConfirmedMovement()
    {
        using var s=new Sandbox();var p=s.Forty;
        // A deliberately fictional extra account/statement with an equal credit.
        // Direct seeding isolates the matching rules from parser/import checks.
        var accountId=Guid.NewGuid().ToString("N");var importId=Guid.NewGuid().ToString("N");
        using(var c=new SqliteConnection("Data Source="+s.Db+";Pooling=False;Foreign Keys=True"))
        {
            c.Open();using var cmd=c.CreateCommand();
            cmd.CommandText="""
              INSERT INTO ledger_accounts VALUES($account,'Fictional third','FICTIONAL THIRD','Novo Banco','EUR');
              INSERT INTO ledger_imports VALUES($import,$account,$hash,1,'test','2025-04-01','2025-04-30',0,4000,0,4000,1,'2025-05-01','test');
              INSERT INTO ledger_movements VALUES($import,1,'2025-04-05','2025-04-05','Fictional alternative',4000,4000,1,1);
              """;
            cmd.Parameters.AddWithValue("$account",accountId);cmd.Parameters.AddWithValue("$import",importId);
            cmd.Parameters.AddWithValue("$hash",new string('b',64));cmd.ExecuteNonQuery();
        }
        var alternatives=s.Transfers.Overview().Suggestions.Where(x=>x.Credit.AmountMinor==4000).ToArray();
        Assert.Equal(2,alternatives.Length);Assert.All(alternatives,a=>Assert.Equal(2L,a.DebitOptions));
        s.Transfers.Confirm(Request(p));
        var other=alternatives.Single(a=>a.Credit.ImportId==importId);
        Assert.Throws<InspectionException>(()=>s.Transfers.Confirm(Request(other)));
        Assert.Single(s.Transfers.Overview().Suggestions);
    }
}
