namespace FinLab.Api;

internal static class InvoiceAllocationSchema
{
    // Replace the legacy one-to-one link atomically; preserve every exact payment.
    public const string Migration="""
        DROP TRIGGER IF EXISTS ledger_invoice_link_validate;
        DROP TRIGGER IF EXISTS ledger_invoice_link_no_update;
        DROP TRIGGER IF EXISTS ledger_transfer_invoice_exclusion;
        ALTER TABLE ledger_invoice_links RENAME TO ledger_invoice_links_v1;
        CREATE TABLE ledger_invoice_links(
          invoice_id TEXT NOT NULL REFERENCES ledger_invoices(id) ON DELETE CASCADE,
          import_id TEXT NOT NULL, sequence INTEGER NOT NULL,
          allocated_minor INTEGER NOT NULL CHECK(typeof(allocated_minor)='integer' AND allocated_minor>0),
          PRIMARY KEY(invoice_id,import_id,sequence),
          FOREIGN KEY(import_id,sequence) REFERENCES ledger_movements(import_id,sequence) ON DELETE CASCADE
        );
        CREATE INDEX ix_invoice_allocation_movement ON ledger_invoice_links(import_id,sequence);
        CREATE TRIGGER ledger_invoice_link_validate BEFORE INSERT ON ledger_invoice_links
        WHEN NOT EXISTS(
          SELECT 1 FROM ledger_invoices v JOIN ledger_movements m ON m.import_id=NEW.import_id AND m.sequence=NEW.sequence
          JOIN ledger_imports i ON i.id=m.import_id JOIN ledger_accounts a ON a.id=i.account_id
          WHERE v.id=NEW.invoice_id AND m.amount_minor<0 AND a.currency=v.currency
          AND ABS(julianday(m.booking_date)-julianday(v.invoice_date))<=30
          AND NOT EXISTS(SELECT 1 FROM ledger_transfer_pairs t WHERE t.debit_import_id=m.import_id AND t.debit_sequence=m.sequence)
          AND NEW.allocated_minor<=v.total_minor-COALESCE((SELECT SUM(allocated_minor) FROM ledger_invoice_links WHERE invoice_id=v.id),0)
          AND NEW.allocated_minor<= -m.amount_minor-COALESCE((SELECT SUM(allocated_minor) FROM ledger_invoice_links WHERE import_id=m.import_id AND sequence=m.sequence),0)
        ) BEGIN SELECT RAISE(ABORT,'invalid invoice allocation'); END;
        CREATE TRIGGER ledger_transfer_invoice_exclusion BEFORE INSERT ON ledger_transfer_pairs
        WHEN EXISTS(SELECT 1 FROM ledger_invoice_links l WHERE l.import_id=NEW.debit_import_id AND l.sequence=NEW.debit_sequence)
        BEGIN SELECT RAISE(ABORT,'undo invoice allocation before confirming transfer'); END;
        CREATE TRIGGER ledger_invoice_link_no_update BEFORE UPDATE ON ledger_invoice_links
        BEGIN SELECT RAISE(ABORT,'undo and reconfirm invoice allocation'); END;
        INSERT INTO ledger_invoice_links SELECT l.invoice_id,l.import_id,l.sequence,v.total_minor FROM ledger_invoice_links_v1 l JOIN ledger_invoices v ON v.id=l.invoice_id;
        DROP TABLE ledger_invoice_links_v1;
        """;
}
