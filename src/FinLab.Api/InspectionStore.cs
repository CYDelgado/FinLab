using FinLab.Core;
using Microsoft.Data.Sqlite;

namespace FinLab.Api;

public sealed record InspectionHistory(string Sha256, string BankHint, string DocumentHint,
    int PageCount, int PagesWithoutText, int CandidateRows, int ByteCount, string InspectedAt);

public sealed class InspectionStore
{
    public const int DatabaseSchemaVersion = 1;
    private readonly string _connectionString;
    public InspectionStore(string databasePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Pooling = false
        }.ToString();
        using var conn = Open();
        DatabaseVersion.RequireSupported(conn, DatabaseSchemaVersion);
        if (DatabaseVersion.Read(conn) == 0) DatabaseVersion.Apply(conn, 1, """
            CREATE TABLE IF NOT EXISTS inspections (
              sha256 TEXT PRIMARY KEY, bank_hint TEXT NOT NULL, document_hint TEXT NOT NULL,
              page_count INTEGER NOT NULL, pages_without_text INTEGER NOT NULL,
              candidate_rows INTEGER NOT NULL, byte_count INTEGER NOT NULL, inspected_at TEXT NOT NULL
            );
            """);
    }

    private SqliteConnection Open()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        return conn;
    }

    // Returns true if this exact file was previously recorded. No PDF text or filenames are persisted.
    public bool Record(InspectionReport report)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO inspections VALUES ($hash, $bank, $kind, $pages, $noText, $rows, $bytes, $at)
            ON CONFLICT(sha256) DO NOTHING;
            """;
        cmd.Parameters.AddWithValue("$hash", report.Sha256);
        cmd.Parameters.AddWithValue("$bank", report.BankHint);
        cmd.Parameters.AddWithValue("$kind", report.DocumentHint);
        cmd.Parameters.AddWithValue("$pages", report.PageCount);
        cmd.Parameters.AddWithValue("$noText", report.PagesWithoutText);
        cmd.Parameters.AddWithValue("$rows", report.CandidateRows);
        cmd.Parameters.AddWithValue("$bytes", report.ByteCount);
        cmd.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
        return cmd.ExecuteNonQuery() == 0;
    }

    public IReadOnlyList<InspectionHistory> History()
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT sha256, bank_hint, document_hint, page_count, pages_without_text, candidate_rows, byte_count, inspected_at FROM inspections ORDER BY inspected_at DESC LIMIT 200;";
        using var reader = cmd.ExecuteReader();
        var rows = new List<InspectionHistory>();
        while (reader.Read()) rows.Add(new InspectionHistory(reader.GetString(0), reader.GetString(1), reader.GetString(2),
            reader.GetInt32(3), reader.GetInt32(4), reader.GetInt32(5), reader.GetInt32(6), reader.GetString(7)));
        return rows;
    }

    public bool Delete(string hash)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM inspections WHERE sha256 = $hash";
        cmd.Parameters.AddWithValue("$hash", hash);
        return cmd.ExecuteNonQuery() > 0;
    }
}
