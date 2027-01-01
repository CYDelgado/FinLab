using System.Globalization;
using System.Text.RegularExpressions;
using FinLab.Core;
using Microsoft.Data.Sqlite;

namespace FinLab.Api;

public sealed record InvoiceCreateRequest(string SourceHash,string Supplier,string? Reference,DateOnly InvoiceDate,string Total,bool Confirmed);
public sealed record InvoiceRecord(string Id,string Supplier,string Reference,string InvoiceDate,long TotalMinor,string? ImportId,int? Sequence,string? AccountName,string? BookingDate,string? Description,long PaidMinor=0,IReadOnlyList<InvoiceAllocation>? Allocations=null);
public sealed record InvoicePage(IReadOnlyList<InvoiceRecord> Invoices,int Offset,bool More);
public sealed record InvoiceLinkRequest(string InvoiceId,MovementKey Movement,bool Confirmed);
public sealed record InvoiceAllocation(string ImportId,int Sequence,string AccountName,string BookingDate,string Description,long AllocatedMinor);
public sealed record AllocationRequest(string InvoiceId,MovementKey Movement,string AmountMinor,bool Confirmed);
public sealed record AllocationCandidate(FinanceMovement Movement,long AvailableMinor);
public sealed record AllocationCandidates(string InvoiceId,long RemainingMinor,IReadOnlyList<AllocationCandidate> Payments,bool More);
public sealed record InvoiceDraft(string? Supplier,string? InvoiceDate,string? Total,IReadOnlyList<string> TotalCandidates);
public sealed record InvoiceCandidates(string InvoiceId,IReadOnlyList<FinanceMovement> Movements,bool More);

public sealed partial class InvoiceStore(LedgerStore ledger)
{
    private static string TextValue(string? value,int max,string label,bool optional=false)
    {
        var t=value?.Trim()??"";
        if((!optional&&t.Length==0)||t.Length>max||t.Any(char.IsControl))throw new InspectionException("Enter a valid "+label+".");
        return t;
    }
    // Only explicit total labels, never subtotals or VAT values. All extracted values remain suggestions.
    [GeneratedRegex(@"^(?:TOTAL(?:\s+(?:A PAGAR|DA FATURA|COM IVA))?|AMOUNT DUE|GRAND TOTAL)\s*[:=]?\s*(?<amount>[0-9][0-9., ]{0,30}[.,][0-9]{2})\s*(?:EUR|€)?\s*$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex TotalLine();
    [GeneratedRegex(@"^(?:DATA(?: DA FATURA)?|INVOICE DATE|DATE)\s*[:=]?\s*(?<date>\d{1,2}[/.-]\d{1,2}[/.-]\d{4}|\d{4}-\d{2}-\d{2})\s*$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex DateLine();
    public static InvoiceDraft Draft(InspectionReport report)
    {
        var lines=report.Pages.SelectMany(p=>p.Lines).Select(l=>l.Text.Trim()).ToArray();
        var candidates=lines.Select(l=>TotalLine().Match(l)).Where(m=>m.Success).Select(m=>m.Groups["amount"].Value.Trim()).Distinct().Take(10).ToArray();
        string? normalized=null;
        if(candidates.Length==1)
        {
            var raw=candidates[0];var separator=raw.LastIndexOf(',')>raw.LastIndexOf('.')?",":".";
            if(ConfigurableStatementParser.TryMoney(raw,separator,"EUR",out var total)&&total>0&&total<=1_000_000_000_000m)
                normalized=total.ToString("F2",CultureInfo.InvariantCulture);
        }
        var dates=new HashSet<string>();
        foreach(var line in lines)
        {
            var match=DateLine().Match(line);
            if(match.Success&&DateOnly.TryParseExact(match.Groups["date"].Value,["d/M/yyyy","d-M-yyyy","d.M.yyyy","yyyy-MM-dd"],CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))
                dates.Add(date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture));
        }
        // Supplier is never guessed from a logo or a customer address.
        return new(null,dates.Count==1?dates.Single():null,normalized,candidates);
    }
    public string Save(InvoiceCreateRequest request)
    {
        if(!request.Confirmed)throw new InspectionException("Verify invoice details against the original PDF before saving.");
        if(request.SourceHash is null||request.SourceHash.Length!=64||!request.SourceHash.All(Uri.IsHexDigit))throw new InspectionException("Inspect the invoice first.");
        var supplier=TextValue(request.Supplier,160,"supplier");var reference=TextValue(request.Reference,120,"invoice reference",true);
        if(request.InvoiceDate.Year is <1900 or >2100||
            !decimal.TryParse(request.Total?.Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var amount)||
            amount<=0||amount>1_000_000_000_000m||amount*100!=decimal.Truncate(amount*100))
            throw new InspectionException("Enter a valid EUR invoice date and positive total with at most two decimal places (e.g. 12.34).");
        long cents=decimal.ToInt64(amount*100);
        string date=request.InvoiceDate.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),hash=request.SourceHash.ToLowerInvariant();
        using var c=ledger.Open();using var tx=c.BeginTransaction();
        using(var cmd=LedgerStore.Command(c,tx,"SELECT id,supplier,reference,invoice_date,total_minor FROM ledger_invoices WHERE source_hash=$hash",("$hash",hash)))
        using(var r=cmd.ExecuteReader())
        {
            if(r.Read())
            {
                if(r.GetString(1)==supplier&&r.GetString(2)==reference&&r.GetString(3)==date&&r.GetInt64(4)==cents)return r.GetString(0);
                throw new InspectionException("This PDF has already been saved with different details. Remove that invoice before replacing it.");
            }
        }
        if(reference.Length>0)
        {
            using var cmd=LedgerStore.Command(c,tx,"SELECT 1 FROM ledger_invoices WHERE supplier=$s COLLATE NOCASE AND reference=$ref COLLATE NOCASE",("$s",supplier),("$ref",reference));
            if(cmd.ExecuteScalar() is not null)throw new InspectionException("An invoice with this supplier and reference already exists. Review it before saving a different PDF.");
        }
        string id=Guid.NewGuid().ToString("N");
        using(var cmd=LedgerStore.Command(c,tx,"INSERT INTO ledger_invoices VALUES($id,$hash,$supplier,$reference,$date,$total,'EUR',$at)",("$id",id),("$hash",hash),("$supplier",supplier),("$reference",reference),("$date",date),("$total",cents),("$at",DateTimeOffset.UtcNow.ToString("O"))))
            cmd.ExecuteNonQuery();
        tx.Commit();return id;
    }
    private static void CheckId(string id){if(!Guid.TryParseExact(id,"N",out _))throw new InspectionException("Invalid invoice identifier.");}
    public InvoicePage List(int offset=0)
    {
        if(offset<0||offset>10_000_000)throw new InspectionException("Invalid invoice page.");
        using var c=ledger.Open();using var tx=c.BeginTransaction();var list=new List<InvoiceRecord>();
        using(var cmd=LedgerStore.Command(c,tx,"SELECT id,supplier,reference,invoice_date,total_minor FROM ledger_invoices ORDER BY invoice_date DESC,id LIMIT 51 OFFSET $offset",("$offset",offset)))
        using(var r=cmd.ExecuteReader())while(r.Read())list.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetInt64(4),null,null,null,null,null));
        var result=new List<InvoiceRecord>();
        foreach(var invoice in list.Take(50))
        {
            var allocations=new List<InvoiceAllocation>();
            using(var cmd=LedgerStore.Command(c,tx,"""
                SELECT l.import_id,l.sequence,a.name,m.booking_date,m.description,l.allocated_minor FROM ledger_invoice_links l
                JOIN ledger_movements m ON m.import_id=l.import_id AND m.sequence=l.sequence
                JOIN ledger_imports i ON i.id=m.import_id JOIN ledger_accounts a ON a.id=i.account_id
                WHERE l.invoice_id=$id ORDER BY m.booking_date,l.import_id,l.sequence
                """,("$id",invoice.Id)))
            using(var r=cmd.ExecuteReader())while(r.Read())allocations.Add(new(r.GetString(0),r.GetInt32(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetInt64(5)));
            var first=allocations.FirstOrDefault();result.Add(invoice with{ImportId=first?.ImportId,Sequence=first?.Sequence,AccountName=first?.AccountName,BookingDate=first?.BookingDate,Description=first?.Description,PaidMinor=allocations.Sum(x=>x.AllocatedMinor),Allocations=allocations});
        }
        tx.Commit();return new(result,offset,list.Count>50);
    }
    public InvoiceCandidates Candidates(string id)
    {
        CheckId(id);using var c=ledger.Open();using var tx=c.BeginTransaction();
        using(var check=LedgerStore.Command(c,tx,"SELECT 1 FROM ledger_invoices WHERE id=$id",("$id",id)))
            if(check.ExecuteScalar() is null)throw new InspectionException("Invoice no longer exists.");
        using var cmd=LedgerStore.Command(c,tx,FinanceStore.MovementQuery+" "+"""
            JOIN ledger_invoices v ON v.id=$id AND m.amount_minor= -v.total_minor AND a.currency=v.currency
            WHERE ABS(julianday(m.booking_date)-julianday(v.invoice_date))<=30
            AND td.id IS NULL AND tc.id IS NULL AND il.invoice_id IS NULL
            AND NOT EXISTS(SELECT 1 FROM ledger_invoice_links already WHERE already.invoice_id=v.id)
            ORDER BY ABS(julianday(m.booking_date)-julianday(v.invoice_date)),m.booking_date,m.import_id,m.sequence LIMIT 51
            """,("$id",id));
        using var r=cmd.ExecuteReader();var list=new List<FinanceMovement>();
        while(r.Read())list.Add(new(r.GetString(0),r.GetInt32(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetInt64(6),
            r.IsDBNull(7)?null:r.GetString(7),null,null));
        return new(id,list.Take(50).ToArray(),list.Count>50);
    }
    public AllocationCandidates PartialCandidates(string id,int offset=0)
    {
        CheckId(id);if(offset<0||offset>10_000_000)throw new InspectionException("Invalid payment page.");
        using var c=ledger.Open();using var tx=c.BeginTransaction();
        var remaining=Remaining(c,tx,id);var payments=new List<AllocationCandidate>();
        if(remaining>0)
        {
            using var cmd=LedgerStore.Command(c,tx,"""
                SELECT m.import_id,m.sequence,a.name,a.bank,m.booking_date,m.description,m.amount_minor,
                  -m.amount_minor-COALESCE((SELECT SUM(l.allocated_minor) FROM ledger_invoice_links l WHERE l.import_id=m.import_id AND l.sequence=m.sequence),0) available
                FROM ledger_movements m JOIN ledger_imports i ON i.id=m.import_id JOIN ledger_accounts a ON a.id=i.account_id
                JOIN ledger_invoices v ON v.id=$id AND v.currency=a.currency
                WHERE m.amount_minor<0 AND ABS(julianday(m.booking_date)-julianday(v.invoice_date))<=30
                  AND NOT EXISTS(SELECT 1 FROM ledger_transfer_pairs t WHERE t.debit_import_id=m.import_id AND t.debit_sequence=m.sequence)
                  AND NOT EXISTS(SELECT 1 FROM ledger_invoice_links l WHERE l.invoice_id=v.id AND l.import_id=m.import_id AND l.sequence=m.sequence)
                  AND -m.amount_minor>COALESCE((SELECT SUM(l.allocated_minor) FROM ledger_invoice_links l WHERE l.import_id=m.import_id AND l.sequence=m.sequence),0)
                ORDER BY CASE WHEN available=$remaining THEN 0 ELSE 1 END,ABS(julianday(m.booking_date)-julianday(v.invoice_date)),m.import_id,m.sequence LIMIT 51 OFFSET $offset
                """,("$id",id),("$remaining",remaining),("$offset",offset));
            using var r=cmd.ExecuteReader();while(r.Read())payments.Add(new(new(r.GetString(0),r.GetInt32(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetInt64(6),null,null,null),r.GetInt64(7)));
        }
        tx.Commit();return new(id,remaining,payments.Take(50).ToArray(),payments.Count>50);
    }
    private static long Remaining(SqliteConnection c,SqliteTransaction tx,string id)
    {
        using var cmd=LedgerStore.Command(c,tx,"SELECT total_minor-COALESCE((SELECT SUM(allocated_minor) FROM ledger_invoice_links WHERE invoice_id=$id),0) FROM ledger_invoices WHERE id=$id",("$id",id));
        return cmd.ExecuteScalar() is long remaining?remaining:throw new InspectionException("Invoice no longer exists.");
    }
    public void Link(InvoiceLinkRequest request)
    {
        if(!request.Confirmed)throw new InspectionException("Confirm that the invoice corresponds to this payment.");
        CheckId(request.InvoiceId);using var c=ledger.Open();using var tx=c.BeginTransaction();var m=FinanceStore.Load(c,tx,request.Movement);
        if(m.AmountMinor>=0||m.TransferId is not null)throw new InspectionException("Select an outgoing payment, not a transfer.");
        using(var check=LedgerStore.Command(c,tx,"SELECT allocated_minor FROM ledger_invoice_links WHERE invoice_id=$invoice AND import_id=$id AND sequence=$seq",("$invoice",request.InvoiceId),("$id",m.ImportId),("$seq",m.Sequence)))
            if(check.ExecuteScalar() is long paid&&paid== -m.AmountMinor&&Remaining(c,tx,request.InvoiceId)==0)return;
        if(m.InvoiceId is not null||Remaining(c,tx,request.InvoiceId)!= -m.AmountMinor)throw new InspectionException("Choose an unallocated equal payment or use partial allocation.");
        InsertAllocation(c,tx,request.InvoiceId,m,-m.AmountMinor);tx.Commit();
    }
    public void Allocate(AllocationRequest request)
    {
        if(!request.Confirmed||!long.TryParse(request.AmountMinor,NumberStyles.None,CultureInfo.InvariantCulture,out long amount)||amount<=0)throw new InspectionException("Confirm a positive allocation in exact cents.");
        CheckId(request.InvoiceId);using var c=ledger.Open();using var tx=c.BeginTransaction();var m=FinanceStore.Load(c,tx,request.Movement);
        if(m.TransferId is not null||m.AmountMinor>=0)throw new InspectionException("Select an outgoing payment, not a transfer.");
        using(var check=LedgerStore.Command(c,tx,"SELECT allocated_minor FROM ledger_invoice_links WHERE invoice_id=$invoice AND import_id=$id AND sequence=$seq",("$invoice",request.InvoiceId),("$id",m.ImportId),("$seq",m.Sequence)))
            if(check.ExecuteScalar() is long paid){if(paid==amount)return;throw new InspectionException("Undo this invoice's allocations before changing a confirmed amount.");}
        if(amount>Remaining(c,tx,request.InvoiceId))throw new InspectionException("Allocation exceeds the outstanding invoice balance.");
        InsertAllocation(c,tx,request.InvoiceId,m,amount);tx.Commit();
    }
    private static void InsertAllocation(SqliteConnection c,SqliteTransaction tx,string invoiceId,FinanceMovement m,long amount)
    {
        try{using var cmd=LedgerStore.Command(c,tx,"INSERT INTO ledger_invoice_links VALUES($invoice,$id,$seq,$amount)",("$invoice",invoiceId),("$id",m.ImportId),("$seq",m.Sequence),("$amount",amount));cmd.ExecuteNonQuery();}
        catch(SqliteException ex) when(ex.SqliteErrorCode==19){throw new InspectionException("Allocation exceeds the available payment or invoice balance, or the payment is outside the date window.");}
    }
    public bool Remove(string id,bool onlyLink)
    {
        CheckId(id);using var c=ledger.Open();using var tx=c.BeginTransaction();
        using var cmd=LedgerStore.Command(c,tx,onlyLink?"DELETE FROM ledger_invoice_links WHERE invoice_id=$id":"DELETE FROM ledger_invoices WHERE id=$id",("$id",id));
        bool removed=cmd.ExecuteNonQuery()>0;tx.Commit();return removed;
    }
}
