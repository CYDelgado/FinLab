using System.Globalization;
using FinLab.Core;
using Microsoft.Data.Sqlite;

namespace FinLab.Api;

public sealed record MonthTrend(string Month,string InflowMinor,string OutflowMinor,string NetMinor,string UncategorisedOutMinor,long MovementCount);
public sealed record AccountCoverage(string AccountId,string AccountName,int CoveredDays,int DaysInYear);
public sealed record RecurringSuggestion(string Merchant,string AmountMinor,int Occurrences,string FirstDate,string LastDate);
public sealed record YearReport(int Year,string InflowMinor,string OutflowMinor,string NetMinor,string UncategorisedOutMinor,IReadOnlyList<MonthTrend> Months,IReadOnlyList<CategoryTotal> Categories,IReadOnlyList<AccountCoverage> Coverage,IReadOnlyList<RecurringSuggestion> Recurring);
public sealed record BudgetRequest(string Month,string CategoryId,string LimitMinor);
public sealed record BudgetLine(string CategoryId,string Label,string LimitMinor,string ActualMinor,string RemainingMinor);

/// <summary>Observed cash flows only, based on immutable ledger rows. Invoice links never create expenses.</summary>
public sealed class PlanningStore(LedgerStore ledger)
{
    public const string BudgetSchema="""
        CREATE TABLE IF NOT EXISTS ledger_budgets(
          month TEXT NOT NULL, category_id TEXT NOT NULL REFERENCES ledger_categories(id) ON DELETE RESTRICT,
          limit_minor INTEGER NOT NULL CHECK(typeof(limit_minor)='integer' AND limit_minor>0),
          PRIMARY KEY(month,category_id)
        );
        CREATE TRIGGER IF NOT EXISTS ledger_budget_direction_insert BEFORE INSERT ON ledger_budgets
        WHEN NOT EXISTS(SELECT 1 FROM ledger_categories WHERE id=NEW.category_id AND kind='debit')
        BEGIN SELECT RAISE(ABORT,'budget requires expense category'); END;
        CREATE TRIGGER IF NOT EXISTS ledger_budget_direction_update BEFORE UPDATE ON ledger_budgets
        WHEN NOT EXISTS(SELECT 1 FROM ledger_categories WHERE id=NEW.category_id AND kind='debit')
        BEGIN SELECT RAISE(ABORT,'budget requires expense category'); END;
        """;
    private static string Iso(DateOnly value)=>value.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    private static string Exact(decimal value)=>FinanceStore.Exact(value);
    public YearReport Year(int year)
    {
        if(year is <1900 or >2100)throw new InspectionException("Choose a year between 1900 and 2100.");
        var start=new DateOnly(year,1,1);var end=start.AddYears(1);int days=end.DayNumber-start.DayNumber;
        using var c=ledger.Open();using var tx=c.BeginTransaction();
        var month=new (decimal In,decimal Out,decimal Unknown,long Count)[12];
        var categories=new Dictionary<(string? Id,string Label,string Kind),(decimal Amount,long Count)>();
        var recurring=new Dictionary<(string Merchant,long Amount),List<DateOnly>>();
        using(var cmd=LedgerStore.Command(c,tx,"""
            SELECT m.booking_date,m.description,m.amount_minor,x.category_id,k.label
            FROM ledger_movements m
            LEFT JOIN ledger_category_assignments x ON x.import_id=m.import_id AND x.sequence=m.sequence
            LEFT JOIN ledger_categories k ON k.id=x.category_id
            WHERE m.booking_date >= $start AND m.booking_date < $end
            AND NOT EXISTS(SELECT 1 FROM ledger_transfer_pairs t WHERE (t.debit_import_id=m.import_id AND t.debit_sequence=m.sequence) OR (t.credit_import_id=m.import_id AND t.credit_sequence=m.sequence))
            ORDER BY m.booking_date
            """,("$start",Iso(start)),("$end",Iso(end))))
        using(var r=cmd.ExecuteReader())while(r.Read())
        {
            var date=DateOnly.ParseExact(r.GetString(0),"yyyy-MM-dd",CultureInfo.InvariantCulture);long amount=r.GetInt64(2);decimal absolute=Math.Abs((decimal)amount);
            ref var m=ref month[date.Month-1];m.Count++;if(amount<0)m.Out+=absolute;else m.In+=absolute;
            string? id=r.IsDBNull(3)?null:r.GetString(3);string label=r.IsDBNull(4)?"Uncategorised":r.GetString(4);string kind=amount<0?"debit":"credit";
            if(id is null&&amount<0)m.Unknown+=absolute;
            var key=(id,label,kind);var total=categories.GetValueOrDefault(key);categories[key]=(total.Amount+absolute,total.Count+1);
            if(amount<0)
            {
                var identity=MerchantCategorizer.Identify(r.GetString(1),kind);
                // Only recognised merchant labels, fixed exact amount, at most one observation each month.
                if(identity.BuiltInCategory is not null&&identity.Label is not null)
                {
                    var rk=(identity.Label,amount);if(!recurring.TryGetValue(rk,out var dates))recurring[rk]=dates=[];dates.Add(date);
                }
            }
        }
        var coverage=new List<AccountCoverage>();
        var accounts=new Dictionary<string,(string Name,HashSet<int> Days)>();
        using(var cmd=LedgerStore.Command(c,tx,"""
            SELECT a.id,a.name,i.period_start,i.period_end FROM ledger_accounts a
            LEFT JOIN ledger_imports i ON i.account_id=a.id AND i.period_end >= $start AND i.period_start < $end
            ORDER BY a.name_key,i.period_start
            """,("$start",Iso(start)),("$end",Iso(end))))
        using(var r=cmd.ExecuteReader())while(r.Read())
        {
            var id=r.GetString(0);if(!accounts.TryGetValue(id,out var item))accounts[id]=item=(r.GetString(1),[]);
            if(r.IsDBNull(2))continue;
            var first=DateOnly.ParseExact(r.GetString(2),"yyyy-MM-dd",CultureInfo.InvariantCulture);
            var last=DateOnly.ParseExact(r.GetString(3),"yyyy-MM-dd",CultureInfo.InvariantCulture);
            for(int d=Math.Max(first.DayNumber,start.DayNumber);d<=Math.Min(last.DayNumber,end.DayNumber-1);d++)item.Days.Add(d);
        }
        foreach(var entry in accounts)coverage.Add(new(entry.Key,entry.Value.Name,entry.Value.Days.Count,days));
        var trend=month.Select((m,i)=>new MonthTrend($"{year:D4}-{i+1:D2}",Exact(m.In),Exact(m.Out),Exact(m.In-m.Out),Exact(m.Unknown),m.Count)).ToArray();
        var breakdown=categories.Select(x=>new CategoryTotal(x.Key.Id,x.Key.Label,x.Key.Kind,Exact(x.Value.Amount),x.Value.Count)).OrderBy(x=>x.Kind).ThenByDescending(x=>decimal.Parse(x.Minor,CultureInfo.InvariantCulture)).ToArray();
        var suggestions=recurring.Where(x=>x.Value.Count>=3&&x.Value.Select(d=>d.Month).Distinct().Count()==x.Value.Count&&x.Value.Zip(x.Value.Skip(1),(a,b)=>b.Month-a.Month==1 && b.DayNumber-a.DayNumber is >=25 and <=35).All(ok=>ok))
            .Select(x=>new RecurringSuggestion(x.Key.Merchant,Exact(-(decimal)x.Key.Amount),x.Value.Count,Iso(x.Value[0]),Iso(x.Value[^1]))).OrderByDescending(x=>x.Occurrences).ThenBy(x=>x.Merchant).Take(100).ToArray();
        tx.Commit();return new(year,Exact(month.Sum(m=>m.In)),Exact(month.Sum(m=>m.Out)),Exact(month.Sum(m=>m.In-m.Out)),Exact(month.Sum(m=>m.Unknown)),trend,breakdown,coverage,suggestions);
    }
    public IReadOnlyList<BudgetLine> Budgets(string month)
    {
        var (start,end)=FinanceStore.Month(month);using var c=ledger.Open();using var tx=c.BeginTransaction();
        var actual=new Dictionary<string,decimal>();
        using(var cmd=LedgerStore.Command(c,tx,"""
            SELECT x.category_id,m.amount_minor FROM ledger_category_assignments x
            JOIN ledger_movements m ON m.import_id=x.import_id AND m.sequence=x.sequence
            WHERE m.booking_date >= $start AND m.booking_date < $end AND m.amount_minor<0
            AND NOT EXISTS(SELECT 1 FROM ledger_transfer_pairs t WHERE t.debit_import_id=m.import_id AND t.debit_sequence=m.sequence)
            """,("$start",start),("$end",end)))
        using(var r=cmd.ExecuteReader())while(r.Read())actual[r.GetString(0)]=actual.GetValueOrDefault(r.GetString(0))-(decimal)r.GetInt64(1);
        var result=new List<BudgetLine>();using(var cmd=LedgerStore.Command(c,tx,"SELECT b.category_id,k.label,b.limit_minor FROM ledger_budgets b JOIN ledger_categories k ON k.id=b.category_id WHERE b.month=$month ORDER BY k.label",("$month",month)))
        using(var r=cmd.ExecuteReader())while(r.Read()) {var value=actual.GetValueOrDefault(r.GetString(0));long limit=r.GetInt64(2);result.Add(new(r.GetString(0),r.GetString(1),Exact(limit),Exact(value),Exact(limit-value)));}
        tx.Commit();return result;
    }
    public void SetBudget(BudgetRequest request)
    {
        _=FinanceStore.Month(request.Month);
        if(!long.TryParse(request.LimitMinor,NumberStyles.None,CultureInfo.InvariantCulture,out long limit)||limit is <=0 or >100_000_000_000_000)throw new InspectionException("Enter a positive budget amount in exact cents.");
        using var c=ledger.Open();using var tx=c.BeginTransaction();
        using(var check=LedgerStore.Command(c,tx,"SELECT kind FROM ledger_categories WHERE id=$id",("$id",request.CategoryId??"")))if((check.ExecuteScalar() as string)!="debit")throw new InspectionException("Choose an expense category.");
        using(var cmd=LedgerStore.Command(c,tx,"INSERT INTO ledger_budgets VALUES($month,$id,$limit) ON CONFLICT(month,category_id) DO UPDATE SET limit_minor=excluded.limit_minor",("$month",request.Month),("$id",request.CategoryId),("$limit",limit)))cmd.ExecuteNonQuery();tx.Commit();
    }
    public bool DeleteBudget(string month,string categoryId)
    {
        _=FinanceStore.Month(month);using var c=ledger.Open();using var cmd=LedgerStore.Command(c,null,"DELETE FROM ledger_budgets WHERE month=$month AND category_id=$id",("$month",month),("$id",categoryId));return cmd.ExecuteNonQuery()>0;
    }
}
