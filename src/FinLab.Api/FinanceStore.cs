using System.Globalization;
using FinLab.Core;
using Microsoft.Data.Sqlite;

namespace FinLab.Api;

public sealed record FinanceCategory(string Id,string Label,string Kind,string GroupId="other-expense",string GroupLabel="Other outflow",bool Custom=false);
public sealed record CategorizeRequest(MovementKey Movement,string? CategoryId,bool Remember=false);
public sealed record BulkCategoryRequest(IReadOnlyList<CategorizeRequest>? Assignments,bool Confirmed);
public sealed record BulkCategoryReceipt(int Saved,int Remembered);
public sealed record FinanceMovement(string ImportId,int Sequence,string AccountName,string Bank,string BookingDate,string Description,long AmountMinor,string? CategoryId,string? TransferId,string? InvoiceId,
    string? MerchantLabel=null,bool CanRemember=false,string? SuggestedCategoryId=null,string? SuggestionSource=null,bool AiEligible=false);
public sealed record CategoryTotal(string? Id,string Label,string Kind,string Minor,long Count);
public sealed record MonthlyFinance(string Month,string OutflowMinor,string InflowMinor,string NetMinor,string TransferOutMinor,string TransferInMinor,
    string UncategorisedOutMinor,string UncategorisedInMinor,long MovementCount,long UncategorisedCount,long TransferMovementCount,long MatchedInvoiceCount,
    IReadOnlyList<CategoryTotal> Categories,IReadOnlyList<FinanceMovement> Movements,int Offset,bool More);
public sealed record OllamaInput(string Description,string Kind);

/// <summary>Derived classifications and monthly analytics; statement rows are not changed.</summary>
public sealed class FinanceStore(LedgerStore ledger)
{
    public const int PageSize=50;
    internal static string Exact(decimal amount)=>amount.ToString("F0",CultureInfo.InvariantCulture);
    internal static (string Start,string End) Month(string month)
    {
        if(!DateOnly.TryParseExact(month+"-01","yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)||date.Year is <1900 or >2100)
            throw new InspectionException("Choose a valid calendar month.");
        return (date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),date.AddMonths(1).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture));
    }
    public IReadOnlyList<FinanceCategory> Categories(){using var c=ledger.Open();return CategoryCatalog.List(c);}
    public FinanceCategory CreateCategory(CreateCategoryRequest request){using var c=ledger.Open();return CategoryCatalog.Create(c,request);}
    public FinanceCategory RenameCategory(string id,RenameCategoryRequest request){using var c=ledger.Open();return CategoryCatalog.Rename(c,id,request);}
    public void RemoveCategory(string id){using var c=ledger.Open();CategoryCatalog.Remove(c,id);}

    public const string MovementQuery="""
        SELECT m.import_id,m.sequence,a.name,a.bank,m.booking_date,m.description,m.amount_minor,
               x.category_id,COALESCE(td.id,tc.id),il.invoice_id
        FROM ledger_movements m JOIN ledger_imports i ON i.id=m.import_id JOIN ledger_accounts a ON a.id=i.account_id
        LEFT JOIN ledger_category_assignments x ON x.import_id=m.import_id AND x.sequence=m.sequence
        LEFT JOIN ledger_transfer_pairs td ON td.debit_import_id=m.import_id AND td.debit_sequence=m.sequence
        LEFT JOIN ledger_transfer_pairs tc ON tc.credit_import_id=m.import_id AND tc.credit_sequence=m.sequence
        LEFT JOIN (SELECT import_id,sequence,MIN(invoice_id) invoice_id FROM ledger_invoice_links GROUP BY import_id,sequence) il ON il.import_id=m.import_id AND il.sequence=m.sequence
        """;
    private static FinanceMovement Read(SqliteDataReader r)=>new(r.GetString(0),r.GetInt32(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetInt64(6),
        r.IsDBNull(7)?null:r.GetString(7),r.IsDBNull(8)?null:r.GetString(8),r.IsDBNull(9)?null:r.GetString(9));
    internal static FinanceMovement Load(SqliteConnection c,SqliteTransaction tx,MovementKey? key)
    {
        if(key is null||!Guid.TryParseExact(key.ImportId,"N",out _)||key.Sequence<1||key.Sequence>60_000)
            throw new InspectionException("Choose a valid ledger movement.");
        using var cmd=LedgerStore.Command(c,tx,MovementQuery+" WHERE m.import_id=$id AND m.sequence=$seq",("$id",key.ImportId),("$seq",key.Sequence));
        using var r=cmd.ExecuteReader();
        if(!r.Read())throw new InspectionException("The selected movement no longer exists.");
        return Read(r);
    }
    public OllamaInput SuggestInput(MovementKey key)
    {
        using var c=ledger.Open();using var tx=c.BeginTransaction();
        var m=Load(c,tx,key);
        if(m.TransferId is not null)throw new InspectionException("Confirmed internal transfers do not need expense categories.");
        var kind=m.AmountMinor<0?"debit":"credit";
        if(!MerchantCategorizer.Identify(m.Description,kind).AiEligible)throw new InspectionException("Transfer-like or cash movement descriptions need manual review.");
        return new(m.Description,kind);
    }
    private static void Assign(SqliteConnection c,SqliteTransaction tx,FinanceMovement m,string? categoryId)
    {
        if(string.IsNullOrEmpty(categoryId))
        {
            using var del=LedgerStore.Command(c,tx,"DELETE FROM ledger_category_assignments WHERE import_id=$id AND sequence=$seq",("$id",m.ImportId),("$seq",m.Sequence));
            del.ExecuteNonQuery();return;
        }
        if(m.TransferId is not null)throw new InspectionException("Confirmed transfers are excluded from income and outflow categories.");
        using(var check=LedgerStore.Command(c,tx,"SELECT kind FROM ledger_categories WHERE id=$cat",("$cat",categoryId)))
        {
            var kind=check.ExecuteScalar() as string;
            if(kind!=(m.AmountMinor<0?"debit":"credit"))throw new InspectionException("Choose a category compatible with the movement direction.");
        }
        using var cmd=LedgerStore.Command(c,tx,"""
            INSERT INTO ledger_category_assignments VALUES($id,$seq,$cat)
            ON CONFLICT(import_id,sequence) DO UPDATE SET category_id=excluded.category_id
            """,("$id",m.ImportId),("$seq",m.Sequence),("$cat",categoryId));cmd.ExecuteNonQuery();
    }
    public void Categorize(CategorizeRequest request)
    {
        using var c=ledger.Open();using var tx=c.BeginTransaction();var m=Load(c,tx,request.Movement);
        Assign(c,tx,m,request.CategoryId);
        if(request.Remember)
        {
            if(string.IsNullOrEmpty(request.CategoryId)||m.TransferId is not null)throw new InspectionException("Choose a valid merchant category before remembering it.");
            var kind=m.AmountMinor<0?"debit":"credit";
            MerchantCategorizer.Remember(c,tx,MerchantCategorizer.Identify(m.Description,kind),kind,request.CategoryId);
        }
        tx.Commit();
    }
    public BulkCategoryReceipt CategorizeBatch(BulkCategoryRequest request)
    {
        if(!request.Confirmed||request.Assignments is null||request.Assignments.Count is <1 or >PageSize)
            throw new InspectionException("Confirm between 1 and 50 selected movements.");
        using var c=ledger.Open();using var tx=c.BeginTransaction();
        var seen=new HashSet<MovementKey>();var learned=new Dictionary<(string Key,string Kind),string>();
        foreach(var item in request.Assignments)
        {
            if(item is null||string.IsNullOrEmpty(item.CategoryId)||item.Movement is null||!seen.Add(item.Movement))
                throw new InspectionException("Each selected movement must have one non-empty category.");
            var m=Load(c,tx,item.Movement);
            if(m.CategoryId is not null||m.TransferId is not null)throw new InspectionException("A selected movement changed. Refresh and review the current categories; nothing in this batch was saved.");
            Assign(c,tx,m,item.CategoryId);
            if(item.Remember)
            {
                var kind=m.AmountMinor<0?"debit":"credit";var identity=MerchantCategorizer.Identify(m.Description,kind);
                if(identity.Key is null)throw new InspectionException("A selected description cannot safely be remembered. Uncheck Remember for that row.");
                var rule=(identity.Key,kind);
                if(learned.TryGetValue(rule,out var existing)&&existing!=item.CategoryId)
                    throw new InspectionException("Two selected rows specify different remembered categories for the same merchant. Resolve the conflict before saving.");
                MerchantCategorizer.Remember(c,tx,identity,kind,item.CategoryId);learned[rule]=item.CategoryId;
            }
        }
        tx.Commit();return new(seen.Count,learned.Count);
    }
    public IReadOnlyList<MerchantRule> MerchantRules()
    {
        using var c=ledger.Open();return MerchantCategorizer.Rules(c,null).Values.OrderBy(r=>r.Merchant,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    public bool ForgetMerchant(string key,string kind)
    {
        if(key.Length!=64||!key.All(Uri.IsHexDigit)||kind is not ("debit" or "credit"))throw new InspectionException("Choose a valid remembered merchant.");
        using var c=ledger.Open();using var cmd=LedgerStore.Command(c,null,"DELETE FROM ledger_merchant_rules WHERE merchant_key=$key AND kind=$kind",("$key",key),("$kind",kind));return cmd.ExecuteNonQuery()>0;
    }
    private static FinanceMovement Decorate(FinanceMovement m,Dictionary<(string Key,string Kind),MerchantRule> learned,Dictionary<string,FinanceCategory> categories)
    {
        if(m.TransferId is not null)return m;
        var kind=m.AmountMinor<0?"debit":"credit";var identity=MerchantCategorizer.Identify(m.Description,kind);
        var rule=identity.Key is null?null:learned.GetValueOrDefault((identity.Key,kind));
        var suggestion=rule?.CategoryId??identity.BuiltInCategory;
        if(m.CategoryId is not null||suggestion is null||!categories.TryGetValue(suggestion,out var category)||category.Kind!=kind)suggestion=null;
        return m with{MerchantLabel=identity.Label,CanRemember=identity.Key is not null,SuggestedCategoryId=suggestion,
            SuggestionSource=suggestion is null?null:rule is null?"merchant-rule":"remembered",AiEligible=identity.AiEligible};
    }
    public IReadOnlyList<string> Months()
    {
        using var c=ledger.Open();using var cmd=LedgerStore.Command(c,null,"SELECT DISTINCT substr(booking_date,1,7) FROM ledger_movements ORDER BY 1 DESC");
        using var r=cmd.ExecuteReader();var months=new List<string>();while(r.Read())months.Add(r.GetString(0));return months;
    }
    public MonthlyFinance Overview(string month,int offset=0,bool unassignedOnly=false)
    {
        var (start,end)=Month(month);
        if(offset<0||offset>10_000_000)throw new InspectionException("Invalid movements page.");
        using var c=ledger.Open();using var tx=c.BeginTransaction();
        decimal debit=0,credit=0,transferOut=0,transferIn=0,unDebit=0,unCredit=0;
        long count=0,unCount=0,transferCount=0,invoiceCount=0;
        var categoryMap=new Dictionary<string,FinanceCategory>();
        using(var ccmd=LedgerStore.Command(c,tx,"SELECT id,label,kind FROM ledger_categories"))
        using(var cr=ccmd.ExecuteReader())while(cr.Read())categoryMap.Add(cr.GetString(0),new(cr.GetString(0),cr.GetString(1),cr.GetString(2)));
        var learned=MerchantCategorizer.Rules(c,tx);
        var totals=new Dictionary<(string? Id,string Kind),(decimal Minor,long Count)>();
        var moves=new List<FinanceMovement>();
        int skipped=0;bool more=false;
        using(var cmd=LedgerStore.Command(c,tx,MovementQuery+" WHERE m.booking_date >= $start AND m.booking_date < $end ORDER BY m.booking_date DESC,m.import_id,m.sequence DESC",("$start",start),("$end",end)))
        using(var r=cmd.ExecuteReader())
        while(r.Read())
        {
            var m=Read(r);count++;
            var kind=m.AmountMinor<0?"debit":"credit";decimal abs=Math.Abs((decimal)m.AmountMinor);
            if(m.TransferId is not null)
            {
                transferCount++;
                if(kind=="debit")transferOut+=abs;else transferIn+=abs;
            }
            else
            {
                if(kind=="debit")debit+=abs;else credit+=abs;
                if(m.InvoiceId is not null)invoiceCount++;
                var cat=m.CategoryId;
                if(cat is null||!categoryMap.TryGetValue(cat,out var info)||info.Kind!=kind)
                {
                    cat=null;unCount++;
                    if(kind=="debit")unDebit+=abs;else unCredit+=abs;
                }
                var key=(cat,kind);var t=totals.GetValueOrDefault(key);
                totals[key]=(t.Minor+abs,t.Count+1);
            }
            if(unassignedOnly&&(m.TransferId is not null||m.CategoryId is not null))continue;
            if(skipped<offset){skipped++;continue;}
            if(moves.Count<PageSize)moves.Add(Decorate(m,learned,categoryMap));else more=true;
        }
        var breakdown=totals.Select(t=>new CategoryTotal(t.Key.Id,t.Key.Id is null?"Uncategorised":categoryMap[t.Key.Id].Label,t.Key.Kind,Exact(t.Value.Minor),t.Value.Count))
            .OrderBy(t=>t.Kind).ThenByDescending(t=>decimal.Parse(t.Minor,CultureInfo.InvariantCulture)).ToArray();
        tx.Commit();
        return new(month,Exact(debit),Exact(credit),Exact(credit-debit),Exact(transferOut),Exact(transferIn),Exact(unDebit),Exact(unCredit),count,unCount,transferCount,invoiceCount,breakdown,moves,offset,more);
    }
}
