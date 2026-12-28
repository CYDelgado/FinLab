using System.Globalization;
using System.Text.RegularExpressions;
using FinLab.Core;
using Microsoft.Data.Sqlite;

namespace FinLab.Api;

public sealed record InvoiceCreateRequest(string SourceHash,string Supplier,string? Reference,DateOnly InvoiceDate,string Total,bool Confirmed);
public sealed record InvoiceRecord(string Id,string Supplier,string Reference,string InvoiceDate,long TotalMinor,string? ImportId,int? Sequence,string? AccountName,string? BookingDate,string? Description);
public sealed record InvoicePage(IReadOnlyList<InvoiceRecord> Invoices,int Offset,bool More);
public sealed record InvoiceLinkRequest(string InvoiceId,MovementKey Movement,bool Confirmed);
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
        using var c=ledger.Open();using var cmd=LedgerStore.Command(c,null,"""
            SELECT v.id,v.supplier,v.reference,v.invoice_date,v.total_minor,l.import_id,l.sequence,a.name,m.booking_date,m.description
            FROM ledger_invoices v LEFT JOIN ledger_invoice_links l ON l.invoice_id=v.id
            LEFT JOIN ledger_movements m ON m.import_id=l.import_id AND m.sequence=l.sequence
            LEFT JOIN ledger_imports i ON i.id=m.import_id LEFT JOIN ledger_accounts a ON a.id=i.account_id
            ORDER BY v.invoice_date DESC,v.id LIMIT 51 OFFSET $offset
            """,("$offset",offset));
        using var r=cmd.ExecuteReader();var list=new List<InvoiceRecord>();
        while(r.Read())list.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetInt64(4),
            r.IsDBNull(5)?null:r.GetString(5),r.IsDBNull(6)?null:r.GetInt32(6),r.IsDBNull(7)?null:r.GetString(7),r.IsDBNull(8)?null:r.GetString(8),r.IsDBNull(9)?null:r.GetString(9)));
        return new(list.Take(50).ToArray(),offset,list.Count>50);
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
    public void Link(InvoiceLinkRequest request)
    {
        if(!request.Confirmed)throw new InspectionException("Confirm that the invoice corresponds to this payment.");
        CheckId(request.InvoiceId);using var c=ledger.Open();using var tx=c.BeginTransaction();
        var m=FinanceStore.Load(c,tx,request.Movement);
        if(m.TransferId is not null||m.AmountMinor>=0)throw new InspectionException("Select an unlinked outgoing payment, not a transfer.");
        using(var cmd=LedgerStore.Command(c,tx,"SELECT import_id,sequence FROM ledger_invoice_links WHERE invoice_id=$id",("$id",request.InvoiceId)))
        using(var r=cmd.ExecuteReader())
        {
            if(r.Read())
            {
                if(r.GetString(0)==m.ImportId&&r.GetInt32(1)==m.Sequence)return;
                throw new InspectionException("Undo the existing invoice link first.");
            }
        }
        using(var cmd=LedgerStore.Command(c,tx,"INSERT INTO ledger_invoice_links VALUES($invoice,$id,$seq)",("$invoice",request.InvoiceId),("$id",m.ImportId),("$seq",m.Sequence)))cmd.ExecuteNonQuery();
        tx.Commit();
    }
    public bool Remove(string id,bool onlyLink)
    {
        CheckId(id);using var c=ledger.Open();using var tx=c.BeginTransaction();
        using var cmd=LedgerStore.Command(c,tx,onlyLink?"DELETE FROM ledger_invoice_links WHERE invoice_id=$id":"DELETE FROM ledger_invoices WHERE id=$id",("$id",id));
        bool removed=cmd.ExecuteNonQuery()==1;tx.Commit();return removed;
    }
}
