using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FinLab.Core;
using Microsoft.Data.Sqlite;

namespace FinLab.Api;

public sealed record LedgerImportRequest(string? ReviewToken,int AccountIndex,string? AccountName,bool Confirmed);
public sealed record LedgerImportReceipt(string AccountId,string ImportId,int MovementCount,bool AlreadyImported,int AutoCategorisedCount=0);
public sealed record LedgerAccountSummary(string Id,string Name,string Bank,string Currency,long StatementCount,long MovementCount);
public sealed record LedgerStatement(string Id,string PeriodStart,string PeriodEnd,long OpeningMinor,long ClosingMinor,long DebitMinor,long CreditMinor,int MovementCount,string ImportedAt);
public sealed record LedgerMovement(string ImportId,int Sequence,string BookingDate,string ValueDate,string Description,long AmountMinor,long BalanceMinor,int SourcePage,int SourceLine);
// Keep LedgerMovement unchanged: it is part of the v0.1.5 import signature.
// This separate read DTO adds link metadata without changing existing deduplication.
public sealed record LedgerMovementView(string ImportId,int Sequence,string BookingDate,string ValueDate,string Description,long AmountMinor,long BalanceMinor,int SourcePage,int SourceLine,string? TransferPairId,string? CategoryLabel=null,string? InvoiceId=null);
public sealed record LedgerAccountDetail(LedgerAccountSummary Account,IReadOnlyList<LedgerStatement> Statements,IReadOnlyList<LedgerMovementView> Movements,int Offset,int PageSize);

/// <summary>EUR reviewed statement imports; exact integer cents; immutable source rows.
/// Source document and account table are immutable for an import, and all writes are atomic.
/// No fuzzy deduplication: overlaps are rejected rather than silently deleting valid movements.</summary>
public sealed class LedgerStore
{
    public const int PageSize=100;
    public const int DatabaseSchemaVersion=3;
    private readonly string _connectionString;
    public const string Schema="""
        CREATE TABLE IF NOT EXISTS ledger_accounts(
          id TEXT PRIMARY KEY, name TEXT NOT NULL, name_key TEXT NOT NULL UNIQUE,
          bank TEXT NOT NULL CHECK(bank IN ('Novo Banco','ActivoBank','Revolut','Other')), currency TEXT NOT NULL CHECK(currency='EUR')
        );
        CREATE TABLE IF NOT EXISTS ledger_imports(
          id TEXT PRIMARY KEY, account_id TEXT NOT NULL REFERENCES ledger_accounts(id),
          source_hash TEXT NOT NULL, source_account_index INTEGER NOT NULL,
          content_signature TEXT NOT NULL, period_start TEXT NOT NULL, period_end TEXT NOT NULL,
          opening_minor INTEGER NOT NULL, closing_minor INTEGER NOT NULL,
          debit_minor INTEGER NOT NULL CHECK(debit_minor>=0), credit_minor INTEGER NOT NULL CHECK(credit_minor>=0),
          movement_count INTEGER NOT NULL CHECK(movement_count>0), imported_at TEXT NOT NULL,
          parser_version TEXT NOT NULL, CHECK(period_start<=period_end),
          UNIQUE(source_hash,source_account_index), UNIQUE(source_hash,account_id)
        );
        CREATE INDEX IF NOT EXISTS ix_ledger_imports_account_period ON ledger_imports(account_id,period_start,period_end);
        CREATE TABLE IF NOT EXISTS ledger_movements(
          import_id TEXT NOT NULL REFERENCES ledger_imports(id) ON DELETE CASCADE,
          sequence INTEGER NOT NULL, booking_date TEXT NOT NULL, value_date TEXT NOT NULL,
          description TEXT NOT NULL, amount_minor INTEGER NOT NULL CHECK(amount_minor<>0),
          balance_minor INTEGER NOT NULL, source_page INTEGER NOT NULL, source_line INTEGER NOT NULL,
          PRIMARY KEY(import_id,sequence), UNIQUE(import_id,source_page,source_line)
        );
        CREATE INDEX IF NOT EXISTS ix_ledger_movements_date ON ledger_movements(booking_date,import_id,sequence);
        CREATE INDEX IF NOT EXISTS ix_ledger_movements_amount_date ON ledger_movements(amount_minor,booking_date,import_id,sequence);
        CREATE TABLE IF NOT EXISTS ledger_transfer_pairs(
          id TEXT PRIMARY KEY,
          debit_import_id TEXT NOT NULL, debit_sequence INTEGER NOT NULL,
          credit_import_id TEXT NOT NULL, credit_sequence INTEGER NOT NULL,
          window_days INTEGER NOT NULL CHECK(window_days BETWEEN 0 AND 7),
          confirmed_at TEXT NOT NULL,
          UNIQUE(debit_import_id,debit_sequence), UNIQUE(credit_import_id,credit_sequence),
          FOREIGN KEY(debit_import_id,debit_sequence) REFERENCES ledger_movements(import_id,sequence) ON DELETE CASCADE,
          FOREIGN KEY(credit_import_id,credit_sequence) REFERENCES ledger_movements(import_id,sequence) ON DELETE CASCADE
        );
        CREATE TRIGGER IF NOT EXISTS ledger_transfer_validate_insert
        BEFORE INSERT ON ledger_transfer_pairs
        WHEN NOT EXISTS (
          SELECT 1 FROM ledger_movements d
          JOIN ledger_imports di ON di.id=d.import_id
          JOIN ledger_accounts da ON da.id=di.account_id
          JOIN ledger_movements c ON c.import_id=NEW.credit_import_id AND c.sequence=NEW.credit_sequence
          JOIN ledger_imports ci ON ci.id=c.import_id
          JOIN ledger_accounts ca ON ca.id=ci.account_id
          WHERE d.import_id=NEW.debit_import_id AND d.sequence=NEW.debit_sequence
            AND d.amount_minor<0 AND c.amount_minor= -d.amount_minor
            AND di.account_id<>ci.account_id AND da.currency=ca.currency
            AND ABS(julianday(c.booking_date)-julianday(d.booking_date))<=NEW.window_days
        )
        BEGIN SELECT RAISE(ABORT,'invalid transfer pair'); END;
        CREATE TRIGGER IF NOT EXISTS ledger_transfer_no_update
        BEFORE UPDATE ON ledger_transfer_pairs
        BEGIN SELECT RAISE(ABORT,'undo and reconfirm transfer pair'); END;

        CREATE TABLE IF NOT EXISTS ledger_categories(
          id TEXT PRIMARY KEY, label TEXT NOT NULL, kind TEXT NOT NULL CHECK(kind IN ('debit','credit'))
        );
        INSERT OR IGNORE INTO ledger_categories VALUES
          ('groceries','Groceries','debit'),('dining','Dining & cafés','debit'),('takeaway','Takeaway & delivery','debit'),
          ('housing','Housing','debit'),('rent','Rent','debit'),('mortgage','Mortgage payments','debit'),
          ('utilities','Utilities & telecom','debit'),('electricity','Electricity','debit'),('gas','Gas','debit'),
          ('water','Water','debit'),('telecom','Telecommunications','debit'),('home-maintenance','Home maintenance','debit'),
          ('home-furnishings','Home furnishings & appliances','debit'),('transport','Transport','debit'),('public-transport','Public transport & passes','debit'),
          ('rail-coach','Rail & intercity coach','debit'),('fuel','Fuel','debit'),('tolls-parking','Tolls & parking','debit'),
          ('taxi-rideshare','Taxi & rideshare','debit'),('car-maintenance','Vehicle maintenance','debit'),('car-rental','Car rental','debit'),
          ('accommodation','Hotels & accommodation','debit'),('flights','Flights','debit'),('travel-activities','Travel activities & attractions','debit'),
          ('travel-other','Other travel expenses','debit'),('health','Health','debit'),('pharmacy','Pharmacy & medication','debit'),
          ('medical-dental','Medical & dental','debit'),('personal-care','Personal care','debit'),('education','Education','debit'),
          ('school','School supplies & fees','debit'),('childcare','Childcare','debit'),('pets','Pets & veterinary','debit'),
          ('shopping','Shopping','debit'),('clothing','Clothing & footwear','debit'),('electronics','Electronics','debit'),
          ('gifts','Gifts','debit'),('leisure','Leisure & subscriptions','debit'),('sports','Sports & fitness','debit'),
          ('subscriptions','Subscriptions','debit'),('entertainment','Entertainment & culture','debit'),('hobbies','Hobbies & games','debit'),
          ('insurance','Insurance','debit'),('tax','Taxes & fees','debit'),('bank-fees','Bank fees & charges','debit'),
          ('debt-repayments','Debt repayments','debit'),('donations','Charitable donations','debit'),('cash-withdrawal','Cash withdrawals (unallocated)','debit'),
          ('other-expense','Other outflow','debit'),('salary','Salary','credit'),('bonus','Bonuses','credit'),
          ('freelance','Freelance & business income','credit'),('benefits','Benefits & allowances','credit'),('refund','Refunds','credit'),
          ('reimbursement','Reimbursements','credit'),('interest','Interest','credit'),('dividends','Dividends','credit'),
          ('rental-income','Rental income','credit'),('other-income','Other inflow','credit');
        CREATE TABLE IF NOT EXISTS ledger_category_details(
          category_id TEXT PRIMARY KEY REFERENCES ledger_categories(id) ON DELETE CASCADE,
          group_id TEXT NOT NULL CHECK(group_id IN ('food','home','transport','travel','health','family','shopping','leisure','financial','other-expense','income')),
          is_custom INTEGER NOT NULL CHECK(is_custom IN (0,1))
        );
        CREATE TRIGGER IF NOT EXISTS ledger_category_group_insert
        BEFORE INSERT ON ledger_category_details
        WHEN NOT EXISTS(SELECT 1 FROM ledger_categories WHERE id=NEW.category_id AND kind=CASE WHEN NEW.group_id='income' THEN 'credit' ELSE 'debit' END)
        BEGIN SELECT RAISE(ABORT,'invalid category group direction'); END;
        CREATE TRIGGER IF NOT EXISTS ledger_category_group_update
        BEFORE UPDATE ON ledger_category_details
        WHEN NOT EXISTS(SELECT 1 FROM ledger_categories WHERE id=NEW.category_id AND kind=CASE WHEN NEW.group_id='income' THEN 'credit' ELSE 'debit' END)
        BEGIN SELECT RAISE(ABORT,'invalid category group direction'); END;
        INSERT OR IGNORE INTO ledger_category_details VALUES
          ('groceries','food',0),('dining','food',0),('takeaway','food',0),('housing','home',0),
          ('rent','home',0),('mortgage','home',0),('utilities','home',0),('electricity','home',0),
          ('gas','home',0),('water','home',0),('telecom','home',0),('home-maintenance','home',0),
          ('home-furnishings','home',0),('transport','transport',0),('public-transport','transport',0),('rail-coach','transport',0),
          ('fuel','transport',0),('tolls-parking','transport',0),('taxi-rideshare','transport',0),('car-maintenance','transport',0),
          ('car-rental','transport',0),('accommodation','travel',0),('flights','travel',0),('travel-activities','travel',0),
          ('travel-other','travel',0),('health','health',0),('pharmacy','health',0),('medical-dental','health',0),
          ('personal-care','health',0),('education','family',0),('school','family',0),('childcare','family',0),
          ('pets','family',0),('shopping','shopping',0),('clothing','shopping',0),('electronics','shopping',0),
          ('gifts','shopping',0),('leisure','leisure',0),('sports','leisure',0),('subscriptions','leisure',0),
          ('entertainment','leisure',0),('hobbies','leisure',0),('insurance','financial',0),('tax','financial',0),
          ('bank-fees','financial',0),('debt-repayments','financial',0),('donations','financial',0),('cash-withdrawal','financial',0),
          ('other-expense','other-expense',0),('salary','income',0),('bonus','income',0),('freelance','income',0),
          ('benefits','income',0),('refund','income',0),('reimbursement','income',0),('interest','income',0),
          ('dividends','income',0),('rental-income','income',0),('other-income','income',0);
        CREATE TABLE IF NOT EXISTS ledger_category_assignments(
          import_id TEXT NOT NULL, sequence INTEGER NOT NULL,
          category_id TEXT NOT NULL REFERENCES ledger_categories(id),
          PRIMARY KEY(import_id,sequence),
          FOREIGN KEY(import_id,sequence) REFERENCES ledger_movements(import_id,sequence) ON DELETE CASCADE
        );
        CREATE TABLE IF NOT EXISTS ledger_merchant_rules(
          merchant_key TEXT NOT NULL, kind TEXT NOT NULL CHECK(kind IN ('debit','credit')),
          merchant_label TEXT NOT NULL, category_id TEXT NOT NULL REFERENCES ledger_categories(id),
          PRIMARY KEY(merchant_key,kind)
        );
        CREATE TRIGGER IF NOT EXISTS ledger_merchant_rule_insert
        BEFORE INSERT ON ledger_merchant_rules
        WHEN NOT EXISTS(SELECT 1 FROM ledger_categories WHERE id=NEW.category_id AND kind=NEW.kind)
        BEGIN SELECT RAISE(ABORT,'invalid merchant category direction'); END;
        CREATE TRIGGER IF NOT EXISTS ledger_merchant_rule_update
        BEFORE UPDATE ON ledger_merchant_rules
        WHEN NOT EXISTS(SELECT 1 FROM ledger_categories WHERE id=NEW.category_id AND kind=NEW.kind)
        BEGIN SELECT RAISE(ABORT,'invalid merchant category direction'); END;
        CREATE TABLE IF NOT EXISTS ledger_invoices(
          id TEXT PRIMARY KEY, source_hash TEXT NOT NULL UNIQUE,
          supplier TEXT NOT NULL, reference TEXT NOT NULL, invoice_date TEXT NOT NULL,
          total_minor INTEGER NOT NULL CHECK(total_minor>0), currency TEXT NOT NULL CHECK(currency='EUR'),
          created_at TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ledger_invoice_links(
          invoice_id TEXT PRIMARY KEY REFERENCES ledger_invoices(id) ON DELETE CASCADE,
          import_id TEXT NOT NULL, sequence INTEGER NOT NULL,
          UNIQUE(import_id,sequence),
          FOREIGN KEY(import_id,sequence) REFERENCES ledger_movements(import_id,sequence) ON DELETE CASCADE
        );
        CREATE TRIGGER IF NOT EXISTS ledger_invoice_link_validate
        BEFORE INSERT ON ledger_invoice_links
        WHEN NOT EXISTS(
          SELECT 1 FROM ledger_invoices v JOIN ledger_movements m
          ON m.import_id=NEW.import_id AND m.sequence=NEW.sequence
          JOIN ledger_imports i ON i.id=m.import_id JOIN ledger_accounts a ON a.id=i.account_id
          WHERE v.id=NEW.invoice_id AND m.amount_minor= -v.total_minor AND a.currency=v.currency
          AND NOT EXISTS(SELECT 1 FROM ledger_transfer_pairs t WHERE t.debit_import_id=m.import_id AND t.debit_sequence=m.sequence)
          AND ABS(julianday(m.booking_date)-julianday(v.invoice_date))<=30
        )
        BEGIN SELECT RAISE(ABORT,'invalid invoice link'); END;
        CREATE TRIGGER IF NOT EXISTS ledger_transfer_invoice_exclusion
        BEFORE INSERT ON ledger_transfer_pairs
        WHEN EXISTS(SELECT 1 FROM ledger_invoice_links l WHERE l.import_id=NEW.debit_import_id AND l.sequence=NEW.debit_sequence)
        BEGIN SELECT RAISE(ABORT,'undo invoice link before confirming transfer'); END;
        CREATE TRIGGER IF NOT EXISTS ledger_invoice_link_no_update
        BEFORE UPDATE ON ledger_invoice_links
        BEGIN SELECT RAISE(ABORT,'undo and reconfirm invoice link'); END;
        """;

    public LedgerStore(string databasePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        _connectionString=new SqliteConnectionStringBuilder{DataSource=databasePath,Pooling=false,ForeignKeys=true}.ToString();
        using var conn=Open();
        DatabaseVersion.RequireSupported(conn, DatabaseSchemaVersion);
        if (DatabaseVersion.Read(conn) == 0)
        {
            MigrateAccounts(conn);
            DatabaseVersion.Apply(conn, 1, Schema);
        }
        if (DatabaseVersion.Read(conn) == 1) DatabaseVersion.Apply(conn, 2, PlanningStore.BudgetSchema);
        if (DatabaseVersion.Read(conn) == 2) DatabaseVersion.Apply(conn, 3, InvoiceAllocationSchema.Migration);
    }
    public const string AccountMigration="""
        ALTER TABLE ledger_accounts RENAME TO ledger_accounts_pre_v020;
        CREATE TABLE ledger_accounts(
          id TEXT PRIMARY KEY, name TEXT NOT NULL, name_key TEXT NOT NULL UNIQUE,
          bank TEXT NOT NULL CHECK(bank IN ('Novo Banco','ActivoBank','Revolut','Other')),
          currency TEXT NOT NULL CHECK(currency='EUR')
        );
        INSERT INTO ledger_accounts SELECT * FROM ledger_accounts_pre_v020;
        DROP TABLE ledger_accounts_pre_v020;
        """;

    private static void MigrateAccounts(SqliteConnection c)
    {
        string? ddl;
        using(var inspect=Command(c,null,"SELECT sql FROM sqlite_master WHERE type='table' AND name='ledger_accounts'"))
            ddl=inspect.ExecuteScalar() as string;
        if(ddl is null||!ddl.Contains("CHECK(bank='Novo Banco')",StringComparison.Ordinal))return;
        using(var setup=Command(c,null,"PRAGMA foreign_keys=OFF; PRAGMA legacy_alter_table=ON;"))setup.ExecuteNonQuery();
        try
        {
            using var tx=c.BeginTransaction();
            using(var migrate=Command(c,tx,AccountMigration))migrate.ExecuteNonQuery();
            using(var check=Command(c,tx,"PRAGMA foreign_key_check"))
            using(var r=check.ExecuteReader())
                if(r.Read())throw new InvalidOperationException("Ledger migration failed foreign key validation.");
            tx.Commit();
        }
        finally
        {
            using var reset=Command(c,null,"PRAGMA legacy_alter_table=OFF; PRAGMA foreign_keys=ON;");reset.ExecuteNonQuery();
        }
    }

    internal SqliteConnection Open()
    {
        var c=new SqliteConnection(_connectionString);
        c.Open();
        using var cmd=c.CreateCommand();cmd.CommandText="PRAGMA secure_delete=ON;";cmd.ExecuteNonQuery();
        return c;
    }
    internal static SqliteCommand Command(SqliteConnection c,SqliteTransaction? tx,string sql,params (string Name,object Value)[] args)
    {
        var cmd=c.CreateCommand();cmd.Transaction=tx;cmd.CommandText=sql;
        foreach(var (name,value) in args)cmd.Parameters.AddWithValue(name,value);
        return cmd;
    }
    private static string NewId()=>Guid.NewGuid().ToString("N");
    private static string Date(DateOnly d)=>d.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    private static long Minor(decimal n)
    {
        if(Math.Abs(n)>1_000_000_000_000m||n*100!=decimal.Truncate(n*100))
            throw new InspectionException("An amount exceeds the supported range or is not exact to cents.");
        return decimal.ToInt64(n*100);
    }
    private static string Name(string? name)
    {
        var s=name?.Trim()??"";
        if(s.Length is <1 or >60 || s.Any(char.IsControl))
            throw new InspectionException("Enter a short local account alias (1–60 characters). Do not use an IBAN or account number.");
        s=s.Normalize(NormalizationForm.FormKC).Trim();
        if(s.Length is <1 or >60 || s.Any(char.IsControl))
            throw new InspectionException("Enter a short local account alias (1–60 characters).");
        return s;
    }
    private static (string Start,string End,long Opening,long Closing,long Debits,long Credits,LedgerMovement[] Rows,string Signature) Validate(NovoBancoAccount account)
    {
        var n=account.Result;var p=n.Preview;
        bool mapped=n.OpeningSource=="USER VERIFIED"&&n.ClosingSource=="USER VERIFIED";
        bool activo=p.Bank=="ActivoBank"&&n.OpeningSource=="SALDO INICIAL"&&n.ClosingSource=="SALDO FINAL"&&
            n.Totals.Status==ActivoBankStatementParser.NoPrintedTotals&&n.Totals.PrintedDebits is null&&n.Totals.PrintedCredits is null;
        if(p.Bank is not ("Novo Banco" or "ActivoBank" or "Revolut" or "Other")||p.Currency!="EUR"||p.Balance.Status!="Matches"||p.ReviewCount!=0||
           p.PagesWithoutText!=0||p.Balance.RunningMismatches!=0||(!activo&&n.Totals.Status!="Matches")||
           n.PeriodStart is null||n.PeriodEnd is null||n.PeriodStart>n.PeriodEnd||n.PeriodStart.Value.Year<1900||n.PeriodEnd.Value.Year>2100||
           (!mapped&&!activo&&(p.Bank!="Novo Banco"||n.OpeningSource!="SALDO ANTERIOR"||n.ClosingSource is not ("SALDO CONTABILÍSTICO" or "SALDO FINAL")))||
           p.Balance.Opening is null||p.Balance.Closing is null||(!activo&&(n.Totals.PrintedDebits is null||n.Totals.PrintedCredits is null)))
            throw new InspectionException("Import requires a printed statement period, accounting balance reconciliation, verified totals where available and no unresolved rows.");
        var rows=p.Rows.Where(r=>r.Status=="Parsed").ToArray();
        if(rows.Length is <1 or >60_000 || rows.Length!=p.ParsedCount||p.Balance.RunningChecks!=rows.Length||
           p.Rows.Any(r=>r.Status=="Review"))
            throw new InspectionException("All movement rows must have matching running balance checks.");
        var opening=Minor(p.Balance.Opening.Value);var closing=Minor(p.Balance.Closing.Value);
        long running=opening,debits=0,credits=0;
        var ledgerRows=new List<LedgerMovement>(rows.Length);
        DateOnly? previous=null;
        foreach(var row in rows)
        {
            if(row.BookingDate is null||(!mapped&&row.ValueDate is null)||row.Amount is null||row.BalanceAfter is null||
               row.BookingDate<n.PeriodStart||row.BookingDate>n.PeriodEnd||previous.HasValue&&row.BookingDate<previous.Value||
               row.RunningCheck!="Matches"||string.IsNullOrWhiteSpace(row.Description)||row.Description.Length>20_000||
               row.Page<1||row.Line<1)
                throw new InspectionException("A parsed movement is missing required fields or has a date or running balance problem.");
            var amount=Minor(row.Amount.Value);var balance=Minor(row.BalanceAfter.Value);
            if(amount==0||checked(running+amount)!=balance)throw new InspectionException("The ledger running balance does not reconcile.");
            running=balance;previous=row.BookingDate;
            if(amount<0)debits=checked(debits-amount);else credits=checked(credits+amount);
            ledgerRows.Add(new("",ledgerRows.Count+1,Date(row.BookingDate.Value),row.ValueDate is null?"":Date(row.ValueDate.Value),row.Description,
                amount,balance,row.Page,row.Line));
        }
        if(running!=closing||(!activo&&(debits!=Minor(n.Totals.PrintedDebits!.Value)||credits!=Minor(n.Totals.PrintedCredits!.Value)))||
            debits!=Minor(p.Debits)||credits!=Minor(p.Credits)||ledgerRows.Select(r=>(r.SourcePage,r.SourceLine)).Distinct().Count()!=rows.Length)
            throw new InspectionException("The ledger totals, balances or source row identities do not reconcile.");
        if(activo)ValidateActivoCheckpoints(p,opening,closing);
        var start=Date(n.PeriodStart.Value);var end=Date(n.PeriodEnd.Value);
        var signature=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{start,end,opening,closing,debits,credits,rows=ledgerRows})));
        return(start,end,opening,closing,debits,credits,ledgerRows.ToArray(),signature);
    }

    private static void ValidateActivoCheckpoints(StatementPreview p,long opening,long closing)
    {
        // Recompute running and page-boundary balances from the server-held preview.
        long current=opening;bool started=false,finished=false;int? carriedPage=null,priorMovementPage=null;int excluded=0;
        foreach(var row in p.Rows)
        {
            if(row.Status=="Ignored")continue;
            if(row.Status=="Excluded")
            {
                if(!started||finished||carriedPage.HasValue||!row.CanExclude||row.BookingDate is not null||row.ValueDate is not null||
                    row.Amount is not null||row.BalanceAfter is not null||!ActivoBankStatementParser.IsNonMovementFragmentText(row.RawText))
                    throw new InspectionException("Invalid ActivoBank fragment exclusion.");
                excluded++;continue;
            }
            if(row.Status=="Opening")
            {
                if(started||finished||row.Description.Trim().ToUpperInvariant()!="SALDO INICIAL"||row.BalanceAfter is null||Minor(row.BalanceAfter.Value)!=current)
                    throw new InspectionException("Invalid ActivoBank opening checkpoint.");
                started=true;priorMovementPage=row.Page;continue;
            }
            if(!started||finished)throw new InspectionException("Unexpected source row outside the ActivoBank account table.");
            if(row.Status=="Parsed")
            {
                if(carriedPage.HasValue||priorMovementPage.HasValue&&priorMovementPage!=row.Page||row.Amount is null)
                    throw new InspectionException("Missing ActivoBank page checkpoint.");
                current=checked(current+Minor(row.Amount.Value));priorMovementPage=row.Page;continue;
            }
            if(row.BalanceAfter is null||Minor(row.BalanceAfter.Value)!=current)
                throw new InspectionException("ActivoBank page or final checkpoint mismatch.");
            if(row.Status=="Checkpoint")
            {
                var label=row.Description.Trim().ToUpperInvariant();
                if(label=="A TRANSPORTAR"&&!carriedPage.HasValue&&(!priorMovementPage.HasValue||priorMovementPage==row.Page))
                    carriedPage=row.Page;
                else if(label=="TRANSPORTE"&&carriedPage.HasValue&&row.Page==carriedPage.Value+1)
                {carriedPage=null;priorMovementPage=row.Page;}
                else throw new InspectionException("ActivoBank page checkpoints do not pair.");
                continue;
            }
            if(row.Status=="Closing"&&row.Description.Trim().ToUpperInvariant()=="SALDO FINAL"&&!carriedPage.HasValue&&
                (!priorMovementPage.HasValue||priorMovementPage==row.Page)&&current==closing)
            {finished=true;continue;}
            throw new InspectionException("Invalid ActivoBank checkpoint or source row.");
        }
        if(!started||!finished||carriedPage.HasValue||excluded!=p.ExcludedCount)throw new InspectionException("Incomplete ActivoBank balance checkpoint chain or invalid exclusion count.");
    }

    public LedgerImportReceipt Import(string sourceHash,NovoBancoAccount account,string? accountName)
    {
        if(sourceHash.Length!=64||!sourceHash.All(Uri.IsHexDigit)||account.Index<1)throw new InspectionException("Invalid inspected source.");
        sourceHash=sourceHash.ToLowerInvariant();
        var name=Name(accountName);var key=name.ToUpperInvariant();
        var d=Validate(account);
        using var c=Open();using var tx=c.BeginTransaction();
        // One account table in an exact source document can be imported only once,
        // even if the user attempts to rename it or assign it to another ledger account.
        using(var cmd=Command(c,tx,"""
            SELECT i.id,i.account_id,a.name_key,i.content_signature,i.movement_count,a.bank,a.currency
            FROM ledger_imports i JOIN ledger_accounts a ON i.account_id=a.id
            WHERE i.source_hash=$hash AND i.source_account_index=$index
            """,("$hash",sourceHash),("$index",account.Index)))
        using(var r=cmd.ExecuteReader())
        {
            if(r.Read())
            {
                if(r.GetString(2)!=key||r.GetString(3)!=d.Signature||r.GetString(5)!=account.Result.Preview.Bank||r.GetString(6)!=account.Result.Preview.Currency)
                    throw new InspectionException("This source account is already imported with a different alias or reviewed result. Remove that import in the ledger before replacing it.");
                return new(r.GetString(1),r.GetString(0),r.GetInt32(4),true);
            }
        }
        string? accountId;
        using(var cmd=Command(c,tx,"SELECT id,bank,currency FROM ledger_accounts WHERE name_key=$key",("$key",key)))
        using(var r=cmd.ExecuteReader())
        {
            accountId=null;
            if(r.Read())
            {
                if(r.GetString(1)!=account.Result.Preview.Bank||r.GetString(2)!=account.Result.Preview.Currency)
                    throw new InspectionException("This alias belongs to a different bank or currency. Choose the correct account.");
                accountId=r.GetString(0);
            }
        }
        if(accountId is null)
        {
            accountId=NewId();
            using var cmd=Command(c,tx,"INSERT INTO ledger_accounts VALUES($id,$name,$key,$bank,'EUR')",
                ("$id",accountId),("$name",name),("$key",key),("$bank",account.Result.Preview.Bank));cmd.ExecuteNonQuery();
        }
        using(var cmd=Command(c,tx,"SELECT 1 FROM ledger_imports WHERE source_hash=$hash AND account_id=$id",
            ("$hash",sourceHash),("$id",accountId)))
            if(cmd.ExecuteScalar() is not null)throw new InspectionException("Another table from this PDF already uses that alias. Choose a separate account alias.");
        var touching=new List<string>();
        var dayBefore=Date(account.Result.PeriodStart!.Value.AddDays(-1));
        var dayAfter=Date(account.Result.PeriodEnd!.Value.AddDays(1));
        // Fully overlapping coverage is never auto-merged. Adjacent statements can
        // share one boundary date, provided the accounting balances connect.
        using(var cmd=Command(c,tx,"""
            SELECT id,period_start,period_end,opening_minor,closing_minor FROM ledger_imports
            WHERE account_id=$id AND period_end >= $start AND period_start <= $end
            """,("$id",accountId),("$start",dayBefore),("$end",dayAfter)))
        using(var r=cmd.ExecuteReader())
        {
            while(r.Read())
            {
                string start=r.GetString(1),end=r.GetString(2);
                bool sameStart=start==d.Start,sameEnd=end==d.End;
                bool previous=(end==d.Start&&!sameStart&&!sameEnd)||end==dayBefore;
                bool next=(start==d.End&&!sameStart&&!sameEnd)||start==dayAfter;
                if(!previous&&!next)throw new InspectionException("This account already has an imported statement covering overlapping dates. Review it in the ledger; no movements were added.");
                if(previous&&r.GetInt64(4)!=d.Opening||next&&r.GetInt64(3)!=d.Closing)
                    throw new InspectionException("Adjacent statement balances do not connect. Confirm the account and printed periods before importing.");
                touching.Add(r.GetString(0));
            }
        }
        // Conservative shared-day duplicate detection. Never delete or collapse
        // identical rows automatically; a repeated purchase may be legitimate.
        foreach(var id in touching)
        {
            var newKeys=d.Rows.Where(r=>r.BookingDate==d.Start||r.BookingDate==d.End)
                .Select(r=>(r.BookingDate,r.AmountMinor,r.BalanceMinor)).ToHashSet();
            using var cmd=Command(c,tx,"""
                SELECT booking_date,amount_minor,balance_minor FROM ledger_movements
                WHERE import_id=$id AND (booking_date=$start OR booking_date=$end)
                """,("$id",id),("$start",d.Start),("$end",d.End));
            using var r=cmd.ExecuteReader();
            while(r.Read())if(newKeys.Contains((r.GetString(0),r.GetInt64(1),r.GetInt64(2))))
                throw new InspectionException("A potentially repeated movement exists on the shared boundary date. Review both statements; no movements were added.");
        }
        var importId=NewId();
        using(var cmd=Command(c,tx,"""
            INSERT INTO ledger_imports(id,account_id,source_hash,source_account_index,content_signature,period_start,period_end,
              opening_minor,closing_minor,debit_minor,credit_minor,movement_count,imported_at,parser_version)
            VALUES($id,$account,$hash,$index,$signature,$start,$end,$opening,$closing,$debits,$credits,$count,$time,$version)
            """,("$id",importId),("$account",accountId),("$hash",sourceHash),("$index",account.Index),("$signature",d.Signature),
            ("$start",d.Start),("$end",d.End),("$opening",d.Opening),("$closing",d.Closing),("$debits",d.Debits),("$credits",d.Credits),
            ("$count",d.Rows.Length),("$time",DateTimeOffset.UtcNow.ToString("O")),("$version",PdfInspector.Version)))
            cmd.ExecuteNonQuery();
        using(var cmd=Command(c,tx,"""
            INSERT INTO ledger_movements VALUES($id,$sequence,$booking,$value,$description,$amount,$balance,$page,$line)
            """,("$id",importId),("$sequence",0),("$booking",""),("$value",""),("$description",""),("$amount",0L),("$balance",0L),("$page",0),("$line",0)))
        {
            cmd.Prepare();
            foreach(var r in d.Rows)
            {
                cmd.Parameters["$sequence"].Value=r.Sequence;cmd.Parameters["$booking"].Value=r.BookingDate;
                cmd.Parameters["$value"].Value=r.ValueDate;cmd.Parameters["$description"].Value=r.Description;
                cmd.Parameters["$amount"].Value=r.AmountMinor;cmd.Parameters["$balance"].Value=r.BalanceMinor;
                cmd.Parameters["$page"].Value=r.SourcePage;cmd.Parameters["$line"].Value=r.SourceLine;
                cmd.ExecuteNonQuery();
            }
        }
        var autoCategorised=MerchantCategorizer.ApplyLearned(c,tx,importId,d.Rows);
        tx.Commit();return new(accountId,importId,d.Rows.Length,false,autoCategorised);
    }

    private const string AccountQuery="""
        SELECT a.id,a.name,a.bank,a.currency,
          (SELECT COUNT(*) FROM ledger_imports i WHERE i.account_id=a.id),
          (SELECT COALESCE(SUM(i.movement_count),0) FROM ledger_imports i WHERE i.account_id=a.id)
        FROM ledger_accounts a
        """;
    private static LedgerAccountSummary AccountRow(SqliteDataReader r)=>new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetInt64(4),r.GetInt64(5));
    public IReadOnlyList<LedgerAccountSummary> Accounts()
    {
        using var c=Open();using var cmd=Command(c,null,AccountQuery+" ORDER BY a.name_key");
        using var r=cmd.ExecuteReader();var list=new List<LedgerAccountSummary>();
        while(r.Read())list.Add(AccountRow(r));return list;
    }
    public LedgerAccountDetail? Detail(string accountId,int offset)
    {
        if(offset<0||offset>10_000_000)throw new InspectionException("Invalid page offset.");
        using var c=Open();using var tx=c.BeginTransaction();
        LedgerAccountSummary account;
        using(var cmd=Command(c,tx,AccountQuery+" WHERE a.id=$id",("$id",accountId)))
        using(var r=cmd.ExecuteReader())
        {if(!r.Read())return null;account=AccountRow(r);}
        var statements=new List<LedgerStatement>();
        using(var cmd=Command(c,tx,"""
            SELECT id,period_start,period_end,opening_minor,closing_minor,debit_minor,credit_minor,movement_count,imported_at
            FROM ledger_imports WHERE account_id=$id ORDER BY period_start DESC,id DESC LIMIT 200
            """,("$id",accountId)))
        using(var r=cmd.ExecuteReader())
            while(r.Read())statements.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetInt64(3),r.GetInt64(4),r.GetInt64(5),r.GetInt64(6),r.GetInt32(7),r.GetString(8)));
        var movements=new List<LedgerMovementView>();
        using(var cmd=Command(c,tx,"""
            SELECT m.import_id,m.sequence,m.booking_date,m.value_date,m.description,m.amount_minor,m.balance_minor,m.source_page,m.source_line,
              COALESCE(d.id,cr.id),cat.label,il.invoice_id
            FROM ledger_movements m JOIN ledger_imports i ON m.import_id=i.id
            LEFT JOIN ledger_transfer_pairs d ON d.debit_import_id=m.import_id AND d.debit_sequence=m.sequence
            LEFT JOIN ledger_transfer_pairs cr ON cr.credit_import_id=m.import_id AND cr.credit_sequence=m.sequence
            LEFT JOIN ledger_category_assignments x ON x.import_id=m.import_id AND x.sequence=m.sequence
            LEFT JOIN ledger_categories cat ON cat.id=x.category_id
            LEFT JOIN (SELECT import_id,sequence,MIN(invoice_id) invoice_id FROM ledger_invoice_links GROUP BY import_id,sequence) il ON il.import_id=m.import_id AND il.sequence=m.sequence
            WHERE i.account_id=$id ORDER BY m.booking_date DESC,i.period_start DESC,m.sequence DESC,i.id DESC
            LIMIT $limit OFFSET $offset
            """,("$id",accountId),("$limit",PageSize),("$offset",offset)))
        using(var r=cmd.ExecuteReader())
            while(r.Read())movements.Add(new(r.GetString(0),r.GetInt32(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetInt64(5),r.GetInt64(6),r.GetInt32(7),r.GetInt32(8),r.IsDBNull(9)?null:r.GetString(9),r.IsDBNull(10)?null:r.GetString(10),r.IsDBNull(11)?null:r.GetString(11)));
        tx.Commit();return new(account,statements,movements,offset,PageSize);
    }
    public bool DeleteImport(string importId)
    {
        using var c=Open();using var tx=c.BeginTransaction();
        using var cmd=Command(c,tx,"DELETE FROM ledger_imports WHERE id=$id",("$id",importId));
        bool result=cmd.ExecuteNonQuery()==1;tx.Commit();return result;
    }
}
