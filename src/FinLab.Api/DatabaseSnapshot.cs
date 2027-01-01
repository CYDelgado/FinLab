using Microsoft.Data.Sqlite;

namespace FinLab.Api;

/// <summary>Cooperative exclusive lease shared by the server and offline snapshot command.</summary>
public sealed class DataDirectoryLease : IDisposable
{
    private readonly FileStream _stream;
    private DataDirectoryLease(FileStream stream) => _stream = stream;
    public static DataDirectoryLease Acquire(string directory)
    {
        Directory.CreateDirectory(directory);
        try { return new(new FileStream(Path.Combine(directory, ".finlab.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)); }
        catch (IOException) { throw new InvalidOperationException("This FinLab data directory is busy. Stop FinLab and any backup operation first."); }
    }
    public void Dispose() => _stream.Dispose();
}

/// <summary>Snapshot both SQLite databases while FinLab is stopped. Never replace an existing directory.</summary>
public static class DatabaseSnapshot
{
    public static void Copy(string sourceDirectory, string destinationDirectory)
    {
        var source = Path.GetFullPath(sourceDirectory);
        var destination = Path.GetFullPath(destinationDirectory);
        if (!Directory.Exists(source) || !File.Exists(Path.Combine(source, "ledger.db")) || !File.Exists(Path.Combine(source, "finlab.db")))
            throw new InvalidOperationException("Choose a FinLab data directory containing both ledger.db and finlab.db.");
        if (Directory.Exists(destination) || File.Exists(destination))
            throw new InvalidOperationException("Choose a new, non-existing destination directory. FinLab never overwrites a backup or ledger.");
        if (Path.GetRelativePath(source, destination) is var relative && !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("Keep the snapshot outside the source data directory.");
        using var lease = DataDirectoryLease.Acquire(source);
        var staging = destination + ".incomplete-" + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(staging);
            foreach (var name in new[] { "ledger.db", "finlab.db" })
            {
                using var original = Open(Path.Combine(source, name), SqliteOpenMode.ReadOnly);
                using var copy = Open(Path.Combine(staging, name), SqliteOpenMode.ReadWriteCreate);
                original.BackupDatabase(copy);
                using var command = copy.CreateCommand(); command.CommandText = "PRAGMA integrity_check";
                if (!string.Equals(command.ExecuteScalar() as string, "ok", StringComparison.Ordinal))
                    throw new InvalidOperationException("Snapshot did not pass SQLite integrity validation.");
                command.CommandText = "PRAGMA foreign_key_check";
                using var rows = command.ExecuteReader();
                if (rows.Read()) throw new InvalidOperationException("Snapshot did not pass foreign key validation.");
            }
            Directory.Move(staging, destination);
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
    }
    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString());
        try { connection.Open(); return connection; } catch { connection.Dispose(); throw; }
    }
}
