using FinLab.Api;
using FinLab.Core;
using Microsoft.Data.Sqlite;

namespace FinLab.Tests;

public sealed class DatabaseSnapshotTests
{
    [Fact]
    public void SnapshotAndRestorePreserveReviewedLedgerAndHistoryWithoutOverwriting()
    {
        var root = Path.Combine(Path.GetTempPath(), "finlab-backup-" + Guid.NewGuid().ToString("N"));
        var original = Path.Combine(root, "original"); var backup = Path.Combine(root, "backup"); var restored = Path.Combine(root, "restored");
        try
        {
            var history = new InspectionStore(Path.Combine(original, "finlab.db"));
            var ledger = new LedgerStore(Path.Combine(original, "ledger.db"));
            var report = new PdfInspector().Inspect(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "samples", "novo-banco-integrated-demo.pdf")));
            history.Record(report);
            var doc = new NovoBancoStatementParser().ParseDocument(new(report.Pages.Select(p => new SourcePage(p.Number,p.Width,p.Height,p.Words)).ToArray()));
            var receipt = ledger.Import(report.Sha256, doc.Accounts[0], "Fictional account");
            using (DataDirectoryLease.Acquire(original)) Assert.Throws<InvalidOperationException>(() => DatabaseSnapshot.Copy(original, backup));
            Assert.False(Directory.Exists(backup));
            DatabaseSnapshot.Copy(original, backup);
            Assert.Throws<InvalidOperationException>(() => DatabaseSnapshot.Copy(original, backup));
            DatabaseSnapshot.Copy(backup, restored);
            Assert.Equal(report.Sha256, Assert.Single(new InspectionStore(Path.Combine(restored, "finlab.db")).History()).Sha256);
            var restoredLedger = new LedgerStore(Path.Combine(restored, "ledger.db"));
            Assert.Equal(30000L, Assert.Single(restoredLedger.Detail(receipt.AccountId, 0)!.Statements).ClosingMinor);
            Assert.True(restoredLedger.Import(report.Sha256, doc.Accounts[0], "Fictional account").AlreadyImported);
            Assert.True(ledger.DeleteImport(receipt.ImportId));
            Assert.Equal(2, restoredLedger.Detail(receipt.AccountId, 0)!.Movements.Count);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void FutureDatabaseVersionIsRejectedWithoutDowngrading()
    {
        var directory = Path.Combine(Path.GetTempPath(), "finlab-version-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(directory, "ledger.db"); _ = new LedgerStore(path);
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
            connection.Open(); using var cmd = connection.CreateCommand(); cmd.CommandText = "PRAGMA user_version=999"; cmd.ExecuteNonQuery();
            Assert.Throws<InvalidOperationException>(() => new LedgerStore(path));
            cmd.CommandText = "PRAGMA user_version"; Assert.Equal(999L, cmd.ExecuteScalar());
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
