using FinLab.Api;
using FinLab.Core;
using Microsoft.Data.Sqlite;

namespace FinLab.Tests;

public sealed class FinanceTests
{
    private static InspectionReport Pdf(string name)=>new PdfInspector().Inspect(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"samples",name)));
    private static IReadOnlyList<SourcePage> Pages(InspectionReport r)=>r.Pages.Select(p=>new SourcePage(p.Number,p.Width,p.Height,p.Words)).ToArray();
    private sealed class Sandbox:IDisposable
    {
        private readonly string _dir=Path.Combine(Path.GetTempPath(),"finlab-finance-test-"+Guid.NewGuid());
        public string Db=>Path.Combine(_dir,"ledger.db");
        public LedgerStore Ledger{get;}
        public FinanceStore Finance{get;}
        public TransferStore Transfers{get;}
        public InvoiceStore Invoices{get;}
        public Sandbox(){Ledger=new(Db);Finance=new(Ledger);Transfers=new(Ledger);Invoices=new(Ledger);}
        public void Dispose(){if(Directory.Exists(_dir))Directory.Delete(_dir,true);}
        public LedgerImportReceipt Mapped(string bank)
        {
            var r=Pdf(bank=="Revolut"?"finlab-revolut-demo.pdf":"finlab-activobank-demo.pdf");
            var input=Layout(bank,r.Sha256);
            var parser=new ConfigurableStatementParser();
            var preview=MappedStatementReview.Build(input,Pages(r),parser);
            // Only fictional explicitly labelled non-transaction metadata may be excluded.
            var exclusions=preview.Accounts[0].Result.Preview.Rows
                .Where(x=>x.Status=="Review"&&(x.RawText.StartsWith("Period:")||x.RawText.StartsWith("Opening:")||
                 x.RawText.StartsWith("Closing:")||x.RawText.StartsWith("Verified total")))
                .Select(x=>new SourceLineRef(x.Page,x.Line)).ToArray();
            if(exclusions.Length>0)preview=MappedStatementReview.Build(input with{ExcludedLines=exclusions},Pages(r),parser);
            return Ledger.Import(r.Sha256,preview.Accounts[0],"Demo "+bank);
        }
        public void Novo()
        {
            var r=Pdf("novo-banco-transfers-demo.pdf");
            var n=new NovoBancoStatementParser().ParseDocument(new(Pages(r)));
            Ledger.Import(r.Sha256,n.Accounts[0],"Demo current");Ledger.Import(r.Sha256,n.Accounts[1],"Demo savings");
        }
        public void All(){Novo();Mapped("Revolut");Mapped("ActivoBank");}
        public void ConfirmAll()
        {
            foreach(var p in Transfers.Overview().Suggestions)Transfers.Confirm(new(new(p.Debit.ImportId,p.Debit.Sequence),new(p.Credit.ImportId,p.Credit.Sequence),3,true));
        }
    }
    private static MappedReviewRequest Layout(string bank,string hash)
    {
        var revolut=bank=="Revolut";
        ColumnMapping[] columns=revolut?
            [new("bookingDate",35,130),new("description",130,300),new("debit",300,391),new("credit",391,470),new("balance",470,580)]:
            [new("bookingDate",35,105),new("valueDate",105,168),new("description",168,345),new("debit",345,420),new("credit",420,480),new("balance",480,580)];
        var mapping=new StatementLayout(bank,"EUR",revolut?".":",",revolut?"month-en":"dmy","dm",2025,"ascending",columns,revolut?"30.00":"100,00",revolut?"104.00":"85,00");
        return new(hash,mapping,new DateOnly(2025,4,1),new DateOnly(2025,4,30),revolut?"18.00":"21,00",revolut?"92.00":"6,00");
    }
    private static MovementKey Key(FinanceMovement m)=>new(m.ImportId,m.Sequence);
    [Fact]
    public void MappedBanksPersistAndCrossBankTransferIsProposed()
    {
        using var s=new Sandbox();s.Mapped("Revolut");s.Mapped("ActivoBank");
        Assert.Equal(new[]{"ActivoBank","Revolut"},s.Ledger.Accounts().Select(a=>a.Bank).OrderBy(a=>a).ToArray());
        var pair=Assert.Single(s.Transfers.Overview().Suggestions);
        Assert.Equal(1200L,pair.Credit.AmountMinor);Assert.Equal(1,pair.GapDays);
    }
    [Fact]
    public void WrongIndependentTotalsDoNotImport()
    {
        using var s=new Sandbox();var r=Pdf("finlab-revolut-demo.pdf");
        var bad=MappedStatementReview.Build(Layout("Revolut",r.Sha256) with{PrintedCredits="999.00"},Pages(r),new());
        Assert.Throws<InspectionException>(()=>s.Ledger.Import(r.Sha256,bad.Accounts[0],"Refused"));
        Assert.Empty(s.Ledger.Accounts());
    }
    [Fact]
    public void MonthlyOverviewExcludesBothTransferSidesAndCategoriesRemainExact()
    {
        using var s=new Sandbox();s.All();Assert.Equal(3,s.Transfers.Overview().Suggestions.Count);s.ConfirmAll();
        var summary=s.Finance.Overview("2025-04");
        Assert.Equal("3400",summary.OutflowMinor);Assert.Equal("8900",summary.InflowMinor);Assert.Equal("5500",summary.NetMinor);
        Assert.Equal("7700",summary.TransferOutMinor);Assert.Equal("7700",summary.TransferInMinor);
        Assert.Equal(6L,summary.TransferMovementCount);
        var groceries=summary.Movements.Single(m=>m.AmountMinor==-1800);
        s.Finance.Categorize(new(Key(groceries),"groceries"));
        var updated=s.Finance.Overview("2025-04");
        Assert.Equal("1800",updated.Categories.Single(c=>c.Id=="groceries").Minor);
        Assert.Equal("1600",updated.UncategorisedOutMinor);
        Assert.Throws<InspectionException>(()=>s.Finance.Categorize(new(Key(groceries),"salary")));
        var transfer=updated.Movements.First(m=>m.TransferId is not null);
        Assert.Throws<InspectionException>(()=>s.Finance.Categorize(new(Key(transfer),"groceries")));
        s.Finance.Categorize(new(Key(groceries),null));
        Assert.Equal("3400",s.Finance.Overview("2025-04").UncategorisedOutMinor);
    }
    [Fact]
    public void InvoiceReviewLinkAndUndoDoNotDoubleCountSpend()
    {
        using var s=new Sandbox();s.All();s.ConfirmAll();
        var report=Pdf("finlab-invoice-demo.pdf");var draft=InvoiceStore.Draft(report);
        Assert.Equal("9.00",draft.Total);Assert.Equal("2025-04-17",draft.InvoiceDate);
        var input=new InvoiceCreateRequest(report.Sha256,"Fictional shop","DEMO-009",new(2025,4,17),"9.00",true);
        var id=s.Invoices.Save(input);Assert.Equal(id,s.Invoices.Save(input));
        var match=Assert.Single(s.Invoices.Candidates(id).Movements);
        Assert.Equal(-900L,match.AmountMinor);
        s.Invoices.Link(new(id,Key(match),true));
        Assert.Equal("3400",s.Finance.Overview("2025-04").OutflowMinor);
        Assert.Equal(1L,s.Finance.Overview("2025-04").MatchedInvoiceCount);
        Assert.Empty(s.Invoices.Candidates(id).Movements);
        Assert.Equal(match.ImportId,Assert.Single(s.Invoices.List().Invoices).ImportId);
        Assert.True(s.Invoices.Remove(id,true));Assert.Single(s.Invoices.Candidates(id).Movements);
        Assert.Equal("3400",s.Finance.Overview("2025-04").OutflowMinor);
    }
    [Fact]
    public void ExistingTransferCannotBeAnInvoicePaymentAndDeletingImportKeepsInvoice()
    {
        using var s=new Sandbox();var active=s.Mapped("ActivoBank");s.Mapped("Revolut");s.ConfirmAll();
        var id=s.Invoices.Save(new(new string('f',64),"Fictional","1",new(2025,4,12),"12.00",true));
        Assert.Empty(s.Invoices.Candidates(id).Movements);
        var transfer=s.Finance.Overview("2025-04").Movements.Single(m=>m.AmountMinor==-1200);
        Assert.Throws<InspectionException>(()=>s.Invoices.Link(new(id,Key(transfer),true)));
        var payment=s.Invoices.Save(new(new string('e',64),"Shop","2",new(2025,4,17),"9.00",true));
        var match=Assert.Single(s.Invoices.Candidates(payment).Movements);s.Invoices.Link(new(payment,Key(match),true));
        Assert.True(s.Ledger.DeleteImport(active.ImportId));
        Assert.Null(s.Invoices.List().Invoices.Single(v=>v.Id==payment).ImportId);
    }
    [Fact]
    public void SplittingAndPartiallyPayingInvoicesNeverOverallocatesOrDuplicatesMovements()
    {
        using var s=new Sandbox();s.All();s.ConfirmAll();
        var first=s.Invoices.Save(new(new string('f',64),"Fictional A","A",new(2025,4,17),"12.00",true));
        var second=s.Invoices.Save(new(new string('e',64),"Fictional B","B",new(2025,4,17),"15.00",true));
        var overview=s.Finance.Overview("2025-04");var nine=overview.Movements.Single(m=>m.AmountMinor==-900);var eighteen=overview.Movements.Single(m=>m.AmountMinor==-1800);
        s.Invoices.Allocate(new(first,Key(nine),"900",true));
        Assert.Throws<InspectionException>(()=>s.Invoices.Allocate(new(second,Key(nine),"1",true)));
        Assert.Equal(300L,s.Invoices.PartialCandidates(first).RemainingMinor);
        s.Invoices.Allocate(new(first,Key(eighteen),"300",true));
        s.Invoices.Allocate(new(second,Key(eighteen),"1500",true));
        Assert.Equal(1200L,s.Invoices.List().Invoices.Single(v=>v.Id==first).PaidMinor);
        Assert.Equal(2,s.Invoices.List().Invoices.Single(v=>v.Id==first).Allocations!.Count);
        Assert.Equal(1500L,s.Invoices.List().Invoices.Single(v=>v.Id==second).PaidMinor);
        Assert.Equal("3400",s.Finance.Overview("2025-04").OutflowMinor);
        Assert.Equal(2L,s.Finance.Overview("2025-04").MatchedInvoiceCount);
        Assert.True(s.Invoices.Remove(first,true));Assert.Equal(0L,s.Invoices.List().Invoices.Single(v=>v.Id==first).PaidMinor);
        Assert.Equal(1500L,s.Invoices.List().Invoices.Single(v=>v.Id==second).PaidMinor);
    }
    [Fact]
    public void AnnualCashFlowsCoverageAndBudgetsUseReviewedExternalMovementsOnly()
    {
        using var s=new Sandbox();s.All();s.ConfirmAll();
        var planning=new PlanningStore(s.Ledger);
        var report=planning.Year(2025);
        Assert.Equal(12,report.Months.Count);Assert.Equal("3400",report.OutflowMinor);Assert.Equal("8900",report.InflowMinor);
        Assert.Equal("5500",report.NetMinor);Assert.Equal(4,report.Coverage.Count);
        Assert.All(report.Coverage,a=>{Assert.Equal(30,a.CoveredDays);Assert.Equal(365,a.DaysInYear);});
        Assert.Equal("0",report.Months[0].OutflowMinor);Assert.Empty(report.Recurring);
        Assert.Throws<InspectionException>(()=>planning.Year(2200));
        var grocery=s.Finance.Overview("2025-04").Movements.Single(m=>m.AmountMinor==-1800);
        s.Finance.Categorize(new(Key(grocery),"groceries"));
        planning.SetBudget(new("2025-04","groceries","1500"));
        var line=Assert.Single(planning.Budgets("2025-04"));Assert.Equal("1800",line.ActualMinor);Assert.Equal("-300",line.RemainingMinor);
        Assert.Equal("1800",planning.Year(2025).Categories.Single(c=>c.Id=="groceries").Minor);
        Assert.Throws<InspectionException>(()=>planning.SetBudget(new("2025-04","salary","1000")));
        Assert.Throws<InspectionException>(()=>planning.SetBudget(new("2025-04","groceries","0")));
        Assert.Empty(planning.Budgets("2025-05"));
        var reopened=new PlanningStore(new LedgerStore(s.Db));Assert.Single(reopened.Budgets("2025-04"));
        Assert.True(reopened.DeleteBudget("2025-04","groceries"));Assert.Empty(reopened.Budgets("2025-04"));
    }
    [Fact]
    public void UpgradePriorSchemaPreservesLinkedTransferAndOldSourceSignature()
    {
        using var s=new Sandbox();s.Novo();s.ConfirmAll();
        // Recreate the old constraint in a stopped test database, so reopening exercises the real migration.
        using(var c=new SqliteConnection("Data Source="+s.Db+";Pooling=False;Foreign Keys=False"))
        {
            c.Open();using var cmd=c.CreateCommand();
            cmd.CommandText="DROP TABLE ledger_invoice_links; DROP TRIGGER ledger_transfer_invoice_exclusion; PRAGMA user_version=0; PRAGMA legacy_alter_table=ON;"+LedgerStore.AccountMigration.Replace("CHECK(bank IN ('Novo Banco','ActivoBank','Revolut','Other'))","CHECK(bank='Novo Banco')");
            cmd.ExecuteNonQuery();
        }
        var reopened=new LedgerStore(s.Db);
        Assert.Equal(2,new TransferStore(reopened).Overview().Confirmed.Count);
        Assert.Equal(2,reopened.Accounts().Count);
        var r=Pdf("novo-banco-transfers-demo.pdf");var doc=new NovoBancoStatementParser().ParseDocument(new(Pages(r)));
        Assert.True(reopened.Import(r.Sha256,doc.Accounts[0],"Demo current").AlreadyImported);
    }
}
