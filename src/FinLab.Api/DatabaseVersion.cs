using Microsoft.Data.Sqlite;

namespace FinLab.Api;

internal static class DatabaseVersion
{
    internal static int Read(SqliteConnection connection)
    {
        using var command = connection.CreateCommand(); command.CommandText = "PRAGMA user_version";
        return Convert.ToInt32(command.ExecuteScalar());
    }
    internal static void RequireSupported(SqliteConnection connection, int latest)
    {
        if (Read(connection) > latest) throw new InvalidOperationException("This database was created by a newer FinLab. Restore a compatible backup or upgrade FinLab.");
    }
    internal static void Apply(SqliteConnection connection, int version, string sql)
    {
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = sql; command.ExecuteNonQuery();
        command.CommandText = "PRAGMA foreign_key_check";
        using (var rows = command.ExecuteReader())
            if (rows.Read()) throw new InvalidOperationException("Database migration failed referential integrity validation.");
        command.CommandText = $"PRAGMA user_version={version}"; command.ExecuteNonQuery();
        transaction.Commit();
    }
}
