using System.Text;
using FinLab.Core;
using Microsoft.Data.Sqlite;

namespace FinLab.Api;

public sealed record CreateCategoryRequest(string? Label,string? Kind,string? GroupId);
public sealed record RenameCategoryRequest(string? Label);
public sealed record CategoryGroup(string Id,string Label,string Kind);

/// <summary>Category metadata is separate from movement assignments. IDs and directions never change.</summary>
public static class CategoryCatalog
{
    public static readonly IReadOnlyList<CategoryGroup> Groups=[
        new("food","Food & dining","debit"),new("home","Home & utilities","debit"),
        new("transport","Transport & vehicles","debit"),new("travel","Travel & accommodation","debit"),
        new("health","Health & personal care","debit"),new("family","Family, education & pets","debit"),
        new("shopping","Shopping & gifts","debit"),new("leisure","Leisure & subscriptions","debit"),
        new("financial","Financial & administrative","debit"),new("other-expense","Other outflow","debit"),
        new("income","Income & reimbursements","credit")
    ];
    private static CategoryGroup Group(string kind,string? id)=>Groups.FirstOrDefault(g=>g.Id==id&&g.Kind==kind)
        ??throw new InspectionException("Choose a category group compatible with its direction.");
    private static string Label(string? raw)
    {
        if(string.IsNullOrWhiteSpace(raw)||raw.Length>120||raw.Any(char.IsControl))throw new InspectionException("Enter a category name of 1–60 characters.");
        string name;
        try{name=string.Join(' ',raw.Normalize(NormalizationForm.FormKC).Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));}
        catch(ArgumentException){throw new InspectionException("Enter a valid category name.");}
        if(name.Length is <1 or >60||name.Any(char.IsControl))throw new InspectionException("Enter a category name of 1–60 characters.");
        return name;
    }
    private static void EnsureUnique(SqliteConnection c,SqliteTransaction tx,string kind,string label,string? exceptId=null)
    {
        using var cmd=LedgerStore.Command(c,tx,"SELECT id,label FROM ledger_categories WHERE kind=$kind",("$kind",kind));
        using var r=cmd.ExecuteReader();while(r.Read())
            if(r.GetString(0)!=exceptId&&string.Equals(Label(r.GetString(1)),label,StringComparison.OrdinalIgnoreCase))
                throw new InspectionException("A category with this name already exists in this direction.");
    }
    internal static FinanceCategory Read(SqliteDataReader r)
    {
        string kind=r.GetString(2);var group=Groups.FirstOrDefault(g=>g.Id==(r.IsDBNull(3)?null:r.GetString(3))&&g.Kind==kind)
            ??Group(kind,kind=="credit"?"income":"other-expense");
        return new(r.GetString(0),r.GetString(1),kind,group.Id,group.Label,!r.IsDBNull(4)&&r.GetInt32(4)==1);
    }
    public const string CatalogQuery="""
        SELECT c.id,c.label,c.kind,d.group_id,d.is_custom FROM ledger_categories c
        LEFT JOIN ledger_category_details d ON d.category_id=c.id
        """;
    internal static IReadOnlyList<FinanceCategory> List(SqliteConnection c)
    {
        using var cmd=LedgerStore.Command(c,null,CatalogQuery+" ORDER BY c.kind,c.label COLLATE NOCASE");
        using var r=cmd.ExecuteReader();var items=new List<FinanceCategory>();while(r.Read())items.Add(Read(r));return items;
    }
    private static FinanceCategory LoadCustom(SqliteConnection c,SqliteTransaction tx,string id)
    {
        using var cmd=LedgerStore.Command(c,tx,CatalogQuery+" WHERE c.id=$id AND d.is_custom=1",("$id",id));
        using var r=cmd.ExecuteReader();if(!r.Read())throw new InspectionException("Only your own custom categories can be renamed or removed.");return Read(r);
    }
    internal static FinanceCategory Create(SqliteConnection c,CreateCategoryRequest request)
    {
        var name=Label(request.Label);var group=Group(request.Kind??"",request.GroupId);
        using var tx=c.BeginTransaction();EnsureUnique(c,tx,group.Kind,name);
        // Bound custom catalog size so category dropdowns and local model prompts remain usable.
        using(var count=LedgerStore.Command(c,tx,"SELECT COUNT(*) FROM ledger_category_details WHERE is_custom=1"))
            if(Convert.ToInt32(count.ExecuteScalar())>=50)throw new InspectionException("You have reached the limit of 50 custom categories. Remove an unused custom category first.");
        var id="custom-"+Guid.NewGuid().ToString("N");
        using(var cmd=LedgerStore.Command(c,tx,"INSERT INTO ledger_categories(id,label,kind) VALUES($id,$label,$kind)",("$id",id),("$label",name),("$kind",group.Kind)))cmd.ExecuteNonQuery();
        using(var cmd=LedgerStore.Command(c,tx,"INSERT INTO ledger_category_details(category_id,group_id,is_custom) VALUES($id,$group,1)",("$id",id),("$group",group.Id)))cmd.ExecuteNonQuery();
        tx.Commit();return new(id,name,group.Kind,group.Id,group.Label,true);
    }
    internal static FinanceCategory Rename(SqliteConnection c,string id,RenameCategoryRequest request)
    {
        var label=Label(request.Label);using var tx=c.BeginTransaction();var category=LoadCustom(c,tx,id);
        EnsureUnique(c,tx,category.Kind,label,id);
        using(var cmd=LedgerStore.Command(c,tx,"UPDATE ledger_categories SET label=$label WHERE id=$id",("$label",label),("$id",id)))cmd.ExecuteNonQuery();
        tx.Commit();return category with{Label=label};
    }
    internal static void Remove(SqliteConnection c,string id)
    {
        using var tx=c.BeginTransaction();LoadCustom(c,tx,id);
        using(var check=LedgerStore.Command(c,tx,"""
            SELECT EXISTS(SELECT 1 FROM ledger_category_assignments WHERE category_id=$id)
                OR EXISTS(SELECT 1 FROM ledger_merchant_rules WHERE category_id=$id)
                OR EXISTS(SELECT 1 FROM ledger_budgets WHERE category_id=$id)
            """,("$id",id)))
            if(Convert.ToInt32(check.ExecuteScalar())!=0)throw new InspectionException("This category is used by saved movements, remembered merchants or budgets. Reassign or clear those first.");
        using(var cmd=LedgerStore.Command(c,tx,"DELETE FROM ledger_categories WHERE id=$id",("$id",id)))cmd.ExecuteNonQuery();
        tx.Commit();
    }
}
