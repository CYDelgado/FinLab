using System.Globalization;
using FinLab.Core;
using Microsoft.Data.Sqlite;

namespace FinLab.Api;

public sealed record MovementKey(string ImportId,int Sequence);
public sealed record TransferMovement(string ImportId,int Sequence,string AccountId,string AccountName,string Currency,
    string BookingDate,string ValueDate,string Description,long AmountMinor,int SourcePage,int SourceLine);
public sealed record TransferCandidate(TransferMovement Debit,TransferMovement Credit,int GapDays,long DebitOptions,long CreditOptions);
public sealed record ConfirmedTransfer(string Id,TransferMovement Debit,TransferMovement Credit,int GapDays,int WindowDays,string ConfirmedAt);
public sealed record TransferOverview(int WindowDays,int PageSize,int SuggestionOffset,int ConfirmedOffset,bool MoreSuggestions,bool MoreConfirmed,
    long ConfirmedCount,string ConfirmedMinor,IReadOnlyList<TransferCandidate> Suggestions,IReadOnlyList<ConfirmedTransfer> Confirmed);
public sealed record ConfirmTransferRequest(MovementKey? Debit,MovementKey? Credit,int WindowDays,bool Confirmed);
public sealed record TransferReceipt(string Id,bool AlreadyConfirmed);

/// <summary>One-to-one, exact-cents links between movements on distinct local accounts.
/// Similar amounts and booking dates are only suggestions; an explicit user decision is required.
/// Both original ledger rows remain immutable and undo only removes their link.</summary>
public sealed class TransferStore(LedgerStore ledger)
{
    public const int DefaultWindow=3;
    public const int MaxWindow=7;
    public const int PageSize=50;

    // Counts are computed before pagination; alternatives are visible even when
    // other possible counterparts are on subsequent pages.
    public const string SuggestionsSql="""
        SELECT d.import_id,d.sequence,da.id,da.name,da.currency,d.booking_date,d.value_date,d.description,d.amount_minor,d.source_page,d.source_line,
               c.import_id,c.sequence,ca.id,ca.name,ca.currency,c.booking_date,c.value_date,c.description,c.amount_minor,c.source_page,c.source_line,
               CAST(ABS(julianday(c.booking_date)-julianday(d.booking_date)) AS INTEGER),
               COUNT(*) OVER(PARTITION BY d.import_id,d.sequence),
               COUNT(*) OVER(PARTITION BY c.import_id,c.sequence)
        FROM ledger_movements d
        JOIN ledger_imports di ON di.id=d.import_id
        JOIN ledger_accounts da ON da.id=di.account_id
        JOIN ledger_movements c ON c.amount_minor= -d.amount_minor
          AND c.booking_date BETWEEN date(d.booking_date,'-'||$days||' days') AND date(d.booking_date,'+'||$days||' days')
        JOIN ledger_imports ci ON ci.id=c.import_id
        JOIN ledger_accounts ca ON ca.id=ci.account_id
        WHERE d.amount_minor<0 AND da.id<>ca.id AND da.currency=ca.currency
          AND NOT EXISTS(SELECT 1 FROM ledger_transfer_pairs p WHERE p.debit_import_id=d.import_id AND p.debit_sequence=d.sequence)
          AND NOT EXISTS(SELECT 1 FROM ledger_transfer_pairs p WHERE p.credit_import_id=c.import_id AND p.credit_sequence=c.sequence)
          AND NOT EXISTS(SELECT 1 FROM ledger_invoice_links l WHERE l.import_id=d.import_id AND l.sequence=d.sequence)
        ORDER BY d.booking_date DESC,23,d.import_id,d.sequence,c.booking_date,c.import_id,c.sequence
        LIMIT $limit OFFSET $offset
        """;

    public const string ConfirmedSql="""
        SELECT d.import_id,d.sequence,da.id,da.name,da.currency,d.booking_date,d.value_date,d.description,d.amount_minor,d.source_page,d.source_line,
               c.import_id,c.sequence,ca.id,ca.name,ca.currency,c.booking_date,c.value_date,c.description,c.amount_minor,c.source_page,c.source_line,
               CAST(ABS(julianday(c.booking_date)-julianday(d.booking_date)) AS INTEGER),
               p.id,p.window_days,p.confirmed_at
        FROM ledger_transfer_pairs p
        JOIN ledger_movements d ON d.import_id=p.debit_import_id AND d.sequence=p.debit_sequence
        JOIN ledger_imports di ON di.id=d.import_id
        JOIN ledger_accounts da ON da.id=di.account_id
        JOIN ledger_movements c ON c.import_id=p.credit_import_id AND c.sequence=p.credit_sequence
        JOIN ledger_imports ci ON ci.id=c.import_id
        JOIN ledger_accounts ca ON ca.id=ci.account_id
        ORDER BY p.confirmed_at DESC,p.id DESC
        LIMIT $limit OFFSET $offset
        """;

    private static void CheckWindow(int days)
    {
        if(days is <0 or >MaxWindow)throw new InspectionException("Choose a booking-date tolerance between 0 and 7 calendar days.");
    }
    private static MovementKey CheckKey(MovementKey? key)
    {
        if(key is null||!Guid.TryParseExact(key.ImportId,"N",out _)||key.Sequence<1||key.Sequence>60_000)
            throw new InspectionException("Select a valid stored movement.");
        return key;
    }
    private static TransferMovement ReadMovement(SqliteDataReader r,int i)=>new(r.GetString(i),r.GetInt32(i+1),r.GetString(i+2),r.GetString(i+3),r.GetString(i+4),
        r.GetString(i+5),r.GetString(i+6),r.GetString(i+7),r.GetInt64(i+8),r.GetInt32(i+9),r.GetInt32(i+10));

    public TransferOverview Overview(int windowDays=DefaultWindow,int suggestionOffset=0,int confirmedOffset=0)
    {
        CheckWindow(windowDays);
        if(suggestionOffset is <0 or >10_000_000||confirmedOffset is <0 or >10_000_000)
            throw new InspectionException("Invalid transfers page offset.");
        using var c=ledger.Open();using var tx=c.BeginTransaction();
        var suggestions=new List<TransferCandidate>();
        using(var cmd=LedgerStore.Command(c,tx,SuggestionsSql,("$days",windowDays),("$limit",PageSize+1),("$offset",suggestionOffset)))
        using(var r=cmd.ExecuteReader())
            while(r.Read())suggestions.Add(new(ReadMovement(r,0),ReadMovement(r,11),r.GetInt32(22),r.GetInt64(23),r.GetInt64(24)));
        var confirmed=new List<ConfirmedTransfer>();
        using(var cmd=LedgerStore.Command(c,tx,ConfirmedSql,("$limit",PageSize+1),("$offset",confirmedOffset)))
        using(var r=cmd.ExecuteReader())
            while(r.Read())confirmed.Add(new(r.GetString(23),ReadMovement(r,0),ReadMovement(r,11),r.GetInt32(22),r.GetInt32(24),r.GetString(25)));
        // Aggregate exact cents in decimal to avoid SQLite's 64-bit SUM overflow,
        // and expose as a string so the browser never rounds a large integer.
        long count=0;decimal confirmedMinor=0;
        using(var cmd=LedgerStore.Command(c,tx,"""
            SELECT m.amount_minor FROM ledger_transfer_pairs p
            JOIN ledger_movements m ON m.import_id=p.debit_import_id AND m.sequence=p.debit_sequence
            """))
        using(var r=cmd.ExecuteReader())
            while(r.Read()){count++;confirmedMinor-=r.GetInt64(0);}
        tx.Commit();
        return new(windowDays,PageSize,suggestionOffset,confirmedOffset,suggestions.Count>PageSize,confirmed.Count>PageSize,
            count,confirmedMinor.ToString("F0",CultureInfo.InvariantCulture),suggestions.Take(PageSize).ToArray(),confirmed.Take(PageSize).ToArray());
    }

    private static TransferMovement Load(SqliteConnection c,SqliteTransaction tx,MovementKey key)
    {
        using var cmd=LedgerStore.Command(c,tx,"""
            SELECT m.import_id,m.sequence,a.id,a.name,a.currency,m.booking_date,m.value_date,m.description,m.amount_minor,m.source_page,m.source_line
            FROM ledger_movements m JOIN ledger_imports i ON i.id=m.import_id JOIN ledger_accounts a ON a.id=i.account_id
            WHERE m.import_id=$id AND m.sequence=$seq
            """,("$id",key.ImportId),("$seq",key.Sequence));
        using var r=cmd.ExecuteReader();
        if(!r.Read())throw new InspectionException("A movement no longer exists in the ledger. Refresh transfer suggestions.");
        return ReadMovement(r,0);
    }
    private static int Gap(string a,string b)
    {
        if(!DateOnly.TryParseExact(a,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var da)||
           !DateOnly.TryParseExact(b,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var db))
            throw new InspectionException("A stored booking date is invalid.");
        return Math.Abs(da.DayNumber-db.DayNumber);
    }
    public TransferReceipt Confirm(ConfirmTransferRequest request)
    {
        if(!request.Confirmed)throw new InspectionException("Confirm that both movements describe the same transfer between your own accounts.");
        CheckWindow(request.WindowDays);
        var debitKey=CheckKey(request.Debit);var creditKey=CheckKey(request.Credit);
        using var c=ledger.Open();using var tx=c.BeginTransaction();
        var debit=Load(c,tx,debitKey);var credit=Load(c,tx,creditKey);
        if(debit.AmountMinor>=0||credit.AmountMinor<=0||debit.AmountMinor==long.MinValue||
            credit.AmountMinor!= -debit.AmountMinor||debit.AccountId==credit.AccountId||debit.Currency!=credit.Currency)
            throw new InspectionException("Transfers must link equal opposite amounts in the same currency on two different accounts.");
        // A retry is idempotent even if the user later changes the suggestions window.
        using(var cmd=LedgerStore.Command(c,tx,"""
            SELECT id,debit_import_id,debit_sequence,credit_import_id,credit_sequence FROM ledger_transfer_pairs
            WHERE (debit_import_id=$di AND debit_sequence=$ds) OR (credit_import_id=$ci AND credit_sequence=$cs)
            """,("$di",debitKey.ImportId),("$ds",debitKey.Sequence),("$ci",creditKey.ImportId),("$cs",creditKey.Sequence)))
        using(var r=cmd.ExecuteReader())
        {
            if(r.Read())
            {
                if(r.GetString(1)==debitKey.ImportId&&r.GetInt32(2)==debitKey.Sequence&&
                   r.GetString(3)==creditKey.ImportId&&r.GetInt32(4)==creditKey.Sequence)
                    return new(r.GetString(0),true);
                throw new InspectionException("A movement is already part of a confirmed transfer. Refresh or undo that link first.");
            }
        }
        if(Gap(debit.BookingDate,credit.BookingDate)>request.WindowDays)
            throw new InspectionException("The booking dates are outside the selected matching window.");
        using(var invoice=LedgerStore.Command(c,tx,"SELECT 1 FROM ledger_invoice_links WHERE import_id=$id AND sequence=$seq",("$id",debitKey.ImportId),("$seq",debitKey.Sequence)))
            if(invoice.ExecuteScalar() is not null)throw new InspectionException("The debit is linked to an invoice. Undo that link before confirming a transfer.");
        var id=Guid.NewGuid().ToString("N");
        using(var cmd=LedgerStore.Command(c,tx,"""
            INSERT INTO ledger_transfer_pairs(id,debit_import_id,debit_sequence,credit_import_id,credit_sequence,window_days,confirmed_at)
            VALUES($id,$di,$ds,$ci,$cs,$days,$at)
            """,("$id",id),("$di",debitKey.ImportId),("$ds",debitKey.Sequence),("$ci",creditKey.ImportId),("$cs",creditKey.Sequence),
            ("$days",request.WindowDays),("$at",DateTimeOffset.UtcNow.ToString("O",CultureInfo.InvariantCulture))))
            cmd.ExecuteNonQuery();
        tx.Commit();return new(id,false);
    }

    public bool Undo(string id)
    {
        if(!Guid.TryParseExact(id,"N",out _))throw new InspectionException("Invalid transfer identifier.");
        using var c=ledger.Open();using var tx=c.BeginTransaction();
        using var cmd=LedgerStore.Command(c,tx,"DELETE FROM ledger_transfer_pairs WHERE id=$id",("$id",id));
        bool removed=cmd.ExecuteNonQuery()==1;tx.Commit();return removed;
    }
}
