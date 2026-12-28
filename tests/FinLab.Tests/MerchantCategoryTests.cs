using FinLab.Api;
using FinLab.Core;

namespace FinLab.Tests;

public sealed class MerchantCategoryTests
{
    private sealed class Sandbox:IDisposable
    {
        private readonly string _dir=Path.Combine(Path.GetTempPath(),"finlab-categories-"+Guid.NewGuid());
        public LedgerStore Ledger{get;}
        public FinanceStore Finance{get;}
        public Sandbox(){Ledger=new(Path.Combine(_dir,"ledger.db"));Finance=new(Ledger);}
        public void Dispose(){if(Directory.Exists(_dir))Directory.Delete(_dir,true);}
        public LedgerImportReceipt Add(char hash,string alias,string bank,params (string Description,decimal Amount)[] items)
        {
            var rows=new List<PreviewRow>();decimal balance=1000,credit=0,debit=0;
            for(int i=0;i<items.Length;i++)
            {
                var item=items[i];balance+=item.Amount;credit+=Math.Max(0,item.Amount);debit+=Math.Max(0,-item.Amount);
                var day=new DateOnly(2025,5,i+1);
                rows.Add(new(1,i+1,"Parsed",item.Description,day,day,item.Description,item.Amount,balance,[],[new(1,i+1)],"Matches"));
            }
            var preview=new StatementPreview(bank,"EUR",rows.Count,0,0,0,0,0,credit,debit,credit-debit,
                new(1000,balance,balance,0,"Matches",rows.Count,0),rows,[]);
            var result=new NovoBancoPreview(preview,new(2025,5,1),new(2025,5,31),2025,"USER VERIFIED","USER VERIFIED",new(debit,credit,"Matches"),[],balance);
            return Ledger.Import(new string(hash,64),new(1,"Fictional account",result),alias);
        }
        public FinanceMovement Row(string description)=>Finance.Overview("2025-05").Movements.Single(m=>m.Description==description);
    }
    private static MovementKey Key(FinanceMovement m)=>new(m.ImportId,m.Sequence);
    [Fact]
    public void BuiltInSuggestionsAreNotAssignmentsAndRespectTokenBoundariesAndDirection()
    {
        using var s=new Sandbox();
        var receipt=s.Add('a',"Synthetic A","Novo Banco",("Compra Cartão **** 123* Continente Example",-12m),
            ("COMPRA 1111 REPSOL EXAMPLE",-7m),("Card payment DECATHLON example",-8m),
            ("XCONTINENTE example",-2m),("TRF DE CONTINENTE",20m),("REFUND EXAMPLE",3m),("TO Example",-11m));
        Assert.Equal(0,receipt.AutoCategorisedCount);
        Assert.Equal("groceries",s.Row("Compra Cartão **** 123* Continente Example").SuggestedCategoryId);
        Assert.Equal("fuel",s.Row("COMPRA 1111 REPSOL EXAMPLE").SuggestedCategoryId);
        Assert.Equal("sports",s.Row("Card payment DECATHLON example").SuggestedCategoryId);
        Assert.Null(s.Row("XCONTINENTE example").SuggestedCategoryId);
        Assert.False(s.Row("TRF DE CONTINENTE").AiEligible);Assert.Null(s.Row("TRF DE CONTINENTE").SuggestedCategoryId);
        Assert.False(s.Row("TO Example").CanRemember);
        Assert.Equal("refund",s.Row("REFUND EXAMPLE").SuggestedCategoryId);
        Assert.All(s.Finance.Overview("2025-05").Movements,m=>Assert.Null(m.CategoryId));
    }
    [Fact]
    public void ApprovedMerchantRuleAppliesOnNewImportAcrossBanksAndCanBeForgotten()
    {
        using var s=new Sandbox();
        var first=s.Add('a',"Synthetic A","Novo Banco",("COMPRA CARTAO 123 CONTINENTE EXAMPLE A",-10m),("COMPRA 123 CONTINENTE EXAMPLE B",-6m));
        var m=s.Row("COMPRA CARTAO 123 CONTINENTE EXAMPLE A");var others=s.Row("COMPRA 123 CONTINENTE EXAMPLE B");
        var receipt=s.Finance.CategorizeBatch(new([new(Key(m),"groceries",true)],true));
        Assert.Equal(1,receipt.Saved);Assert.Equal(1,receipt.Remembered);
        Assert.Equal("remembered",s.Row(others.Description).SuggestionSource);Assert.Null(s.Row(others.Description).CategoryId);
        var second=s.Add('b',"Synthetic B","ActivoBank",("COMPRA 5678 CONTINENTE EXAMPLE C",-7m),("TRF P CONTINENTE",-5m));
        Assert.Equal(1,second.AutoCategorisedCount);Assert.Equal("groceries",s.Row("COMPRA 5678 CONTINENTE EXAMPLE C").CategoryId);
        Assert.Null(s.Row("TRF P CONTINENTE").CategoryId);
        Assert.True(s.Add('a',"Synthetic A","Novo Banco",("COMPRA CARTAO 123 CONTINENTE EXAMPLE A",-10m),("COMPRA 123 CONTINENTE EXAMPLE B",-6m)).AlreadyImported);
        var rule=Assert.Single(s.Finance.MerchantRules());Assert.True(s.Finance.ForgetMerchant(rule.Key,rule.Kind));
        Assert.Equal("groceries",s.Row(m.Description).CategoryId);
        Assert.Equal(0,s.Add('c',"Synthetic C","Revolut",("Continente EXAMPLE D",-4m)).AutoCategorisedCount);
        Assert.Empty(s.Finance.MerchantRules());
    }
    [Fact]
    public void BulkApprovalIsAtomicAndRejectsWrongDirectionDuplicateAndStaleRows()
    {
        using var s=new Sandbox();s.Add('a',"Synthetic A","Novo Banco",("COMPRA CONTINENTE EXAMPLE A",-10m),("COMPRA REPSOL EXAMPLE",-7m));
        var first=Key(s.Row("COMPRA CONTINENTE EXAMPLE A"));var second=Key(s.Row("COMPRA REPSOL EXAMPLE"));
        Assert.Throws<InspectionException>(()=>s.Finance.CategorizeBatch(new([new(first,"groceries",true),new(second,"salary")],true)));
        Assert.Empty(s.Finance.MerchantRules());Assert.All(s.Finance.Overview("2025-05").Movements,m=>Assert.Null(m.CategoryId));
        Assert.Throws<InspectionException>(()=>s.Finance.CategorizeBatch(new([new(first,"groceries"),new(first,"groceries")],true)));
        Assert.Throws<InspectionException>(()=>s.Finance.CategorizeBatch(new([new(first,"groceries")],false)));
        s.Finance.Categorize(new(first,"shopping"));
        Assert.Throws<InspectionException>(()=>s.Finance.CategorizeBatch(new([new(second,"fuel"),new(first,"groceries")],true)));
        Assert.Null(s.Row("COMPRA REPSOL EXAMPLE").CategoryId);
        Assert.Equal("shopping",s.Row("COMPRA CONTINENTE EXAMPLE A").CategoryId);
    }
    [Fact]
    public void UnknownMerchantRulesAreExactAndConflictingRulesRollBack()
    {
        using var s=new Sandbox();s.Add('a',"Synthetic A","Revolut",("COMPRA 1234 SAMPLE STUDIO",-5m),("COMPRA 5678 SAMPLE STUDIO",-6m),("COMPRA SAMPLE STUDIO 987654321",-7m));
        var a=s.Row("COMPRA 1234 SAMPLE STUDIO");var b=s.Row("COMPRA 5678 SAMPLE STUDIO");
        Assert.Throws<InspectionException>(()=>s.Finance.CategorizeBatch(new([new(Key(a),"shopping",true),new(Key(b),"sports",true)],true)));
        Assert.Empty(s.Finance.MerchantRules());Assert.Null(s.Row(a.Description).CategoryId);Assert.Null(s.Row(b.Description).CategoryId);
        Assert.False(s.Row("COMPRA SAMPLE STUDIO 987654321").CanRemember);
        s.Finance.Categorize(new(Key(a),"shopping",true));
        var receipt=s.Add('b',"Synthetic B","ActivoBank",("COMPRA 9999 SAMPLE STUDIO CONTACTLESS",-7m),("COMPRA 9999 SAMPLE STUDIO TWO",-9m));
        Assert.Equal(1,receipt.AutoCategorisedCount);Assert.Equal("shopping",s.Row("COMPRA 9999 SAMPLE STUDIO CONTACTLESS").CategoryId);
        Assert.Null(s.Row("COMPRA 9999 SAMPLE STUDIO TWO").CategoryId);
    }
    [Fact]
    public void TransfersRemainSeparateEvenIfCategoryWasAutomaticallyAppliedBeforeLinking()
    {
        using var s=new Sandbox();s.Add('a',"Synthetic A","Novo Banco",("COMPRA CONTINENTE EXAMPLE",-3m));
        s.Finance.Categorize(new(Key(s.Row("COMPRA CONTINENTE EXAMPLE")),"groceries",true));
        s.Add('b',"Synthetic B","ActivoBank",("COMPRA CONTINENTE EXAMPLE TWO",-25m));
        s.Add('c',"Synthetic C","Revolut",("TRANSFER RECEIVED",25m));
        var debit=s.Row("COMPRA CONTINENTE EXAMPLE TWO");var credit=s.Row("TRANSFER RECEIVED");
        Assert.Equal("groceries",debit.CategoryId);
        new TransferStore(s.Ledger).Confirm(new(Key(debit),Key(credit),3,true));
        Assert.Throws<InspectionException>(()=>s.Finance.CategorizeBatch(new([new(Key(credit),"other-income")],true)));
        var summary=s.Finance.Overview("2025-05");Assert.Equal("300",summary.OutflowMinor);Assert.Equal("0",summary.InflowMinor);
        Assert.Equal("2500",summary.TransferOutMinor);Assert.Equal("2500",summary.TransferInMinor);
        Assert.Equal("300",Assert.Single(summary.Categories.Where(c=>c.Id=="groceries")).Minor);
    }

    [Fact]
    public void ExpandedTravelAndTransportCatalogueSuggestsGranularCategories()
    {
        using var s=new Sandbox();
        var categories=s.Finance.Categories();Assert.Equal(59,categories.Count);
        Assert.Equal("Travel & accommodation",categories.Single(c=>c.Id=="accommodation").GroupLabel);
        Assert.Equal("Transport & vehicles",categories.Single(c=>c.Id=="public-transport").GroupLabel);
        Assert.Equal("Transport",categories.Single(c=>c.Id=="transport").Label);
        s.Add('a',"Synthetic A","Novo Banco",("COMPRA CARTAO 123 HOTEL EXAMPLE",-10m),
            ("COMPRA 1111 CARRIS TEST",-5m),("NAVEGANTE EXAMPLE",-4m),("REDE EXPRESSOS EXAMPLE",-5m),
            ("BOOKING.COM EXAMPLE",-10m),("VIA VERDE EXAMPLE",-5m),("EASYJET EXAMPLE",-8m),("UBER TRIP EXAMPLE",-2m));
        var expected=new[]{("COMPRA CARTAO 123 HOTEL EXAMPLE","accommodation"),("COMPRA 1111 CARRIS TEST","public-transport"),
            ("NAVEGANTE EXAMPLE","public-transport"),("REDE EXPRESSOS EXAMPLE","rail-coach"),("BOOKING.COM EXAMPLE","accommodation"),
            ("VIA VERDE EXAMPLE","tolls-parking"),("EASYJET EXAMPLE","flights"),("UBER TRIP EXAMPLE","taxi-rideshare")};
        foreach(var (desc,cat) in expected){var m=s.Row(desc);Assert.Equal(cat,m.SuggestedCategoryId);Assert.Null(m.CategoryId);}
    }
    [Fact]
    public void CustomCategoryCanBeCreatedRenamedAndUsedInOverview()
    {
        using var s=new Sandbox();s.Add('a',"Synthetic A","Revolut",("EXAMPLE PURCHASE",-10m));
        var category=s.Finance.CreateCategory(new("  Weekend   stays  ","debit","travel"));
        Assert.True(category.Custom);Assert.Equal("Weekend stays",category.Label);Assert.Equal("travel",category.GroupId);
        Assert.Contains(s.Finance.Categories(),c=>c.Id==category.Id&&c.Custom);
        var move=s.Row("EXAMPLE PURCHASE");s.Finance.Categorize(new(Key(move),category.Id));
        var named=s.Finance.RenameCategory(category.Id,new("Weekend accommodation"));Assert.Equal(category.Id,named.Id);
        Assert.Equal(category.Id,s.Row(move.Description).CategoryId);
        var total=Assert.Single(s.Finance.Overview("2025-05").Categories.Where(c=>c.Id==category.Id));
        Assert.Equal("Weekend accommodation",total.Label);Assert.Equal("1000",total.Minor);
        Assert.Throws<InspectionException>(()=>s.Finance.RemoveCategory(category.Id));
        s.Finance.Categorize(new(Key(move),null));s.Finance.RemoveCategory(category.Id);
        Assert.DoesNotContain(s.Finance.Categories(),c=>c.Id==category.Id);
    }
    [Fact]
    public void CustomCatalogueRejectsDuplicateNamesWrongDirectionAndBuiltInMutation()
    {
        using var s=new Sandbox();var c=s.Finance.CreateCategory(new("Example pass","debit","transport"));
        Assert.Throws<InspectionException>(()=>s.Finance.CreateCategory(new("  example  pass ","debit","travel")));
        Assert.Throws<InspectionException>(()=>s.Finance.CreateCategory(new("Bad","credit","travel")));
        Assert.Throws<InspectionException>(()=>s.Finance.CreateCategory(new("Bad","debit","income")));
        Assert.Throws<InspectionException>(()=>s.Finance.CreateCategory(new("","debit","travel")));
        Assert.Throws<InspectionException>(()=>s.Finance.CreateCategory(new("Hotels & accommodation","debit","travel")));
        Assert.Throws<InspectionException>(()=>s.Finance.RenameCategory(c.Id,new("Transport")));
        Assert.Throws<InspectionException>(()=>s.Finance.RenameCategory("transport",new("New transport")));
        Assert.Throws<InspectionException>(()=>s.Finance.RemoveCategory("accommodation"));
        var income=s.Finance.CreateCategory(new("Example pass","credit","income"));Assert.Equal("credit",income.Kind);
        s.Finance.RemoveCategory(income.Id);Assert.Contains(s.Finance.Categories(),x=>x.Id==c.Id);
    }
    [Fact]
    public void CustomCategorySupportsRememberedRulesAndCannotBeDeletedWhileUsed()
    {
        using var s=new Sandbox();var c=s.Finance.CreateCategory(new("City travel card","debit","transport"));
        s.Add('a',"Synthetic A","Novo Banco",("COMPRA 1234 CARRIS EXAMPLE ONE",-10m));
        var first=s.Row("COMPRA 1234 CARRIS EXAMPLE ONE");s.Finance.CategorizeBatch(new([new(Key(first),c.Id,true)],true));
        s.Finance.Categorize(new(Key(first),null)); // rule alone still references the category
        Assert.Throws<InspectionException>(()=>s.Finance.RemoveCategory(c.Id));
        var receipt=s.Add('b',"Synthetic B","ActivoBank",("COMPRA 5678 CARRIS EXAMPLE TWO",-6m));
        Assert.Equal(1,receipt.AutoCategorisedCount);var second=s.Row("COMPRA 5678 CARRIS EXAMPLE TWO");Assert.Equal(c.Id,second.CategoryId);
        var rule=Assert.Single(s.Finance.MerchantRules());s.Finance.ForgetMerchant(rule.Key,rule.Kind);
        Assert.Throws<InspectionException>(()=>s.Finance.RemoveCategory(c.Id));
        s.Finance.Categorize(new(Key(second),null));s.Finance.RemoveCategory(c.Id);
        Assert.Empty(s.Finance.MerchantRules());
    }
    [Fact]
    public void ExistingBroadTransportRulesRemainAuthoritativeUntilUserChangesThem()
    {
        using var s=new Sandbox();s.Add('a',"Synthetic A","Novo Banco",("COMPRA CARRIS EXAMPLE ONE",-5m));
        var first=s.Row("COMPRA CARRIS EXAMPLE ONE");s.Finance.Categorize(new(Key(first),"transport",true));
        var receipt=s.Add('b',"Synthetic B","ActivoBank",("COMPRA CARRIS EXAMPLE TWO",-7m));
        Assert.Equal(1,receipt.AutoCategorisedCount);Assert.Equal("transport",s.Row("COMPRA CARRIS EXAMPLE TWO").CategoryId);
        Assert.Equal("transport",s.Row(first.Description).CategoryId);
    }
}
