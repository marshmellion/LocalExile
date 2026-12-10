using GameServer.Storage;
using Microsoft.Data.Sqlite;

namespace GameServer.Gateway.Tests;

public sealed class WorldSchemaMigrationTests
{
    static void Exec(SqliteConnection db, string sql)
    {
        using var c = db.CreateCommand();
        c.CommandText = sql;
        c.ExecuteNonQuery();
    }

    static object? Scalar(SqliteConnection db, string sql)
    {
        using var c = db.CreateCommand();
        c.CommandText = sql;
        return c.ExecuteScalar();
    }

    [Fact]
    public void Update_resets_legacy_pre_rebuild_world_schema_once_and_rebuilds_cleanly()
    {
        string root = Path.Combine(Path.GetTempPath(), "le-world-migrate-" + Guid.NewGuid().ToString("N"));
        string worldPath = Path.Combine(root, "world.db");
        try
        {
            Directory.CreateDirectory(root);
            using (var db = SqlUpdater.Open(worldPath))
            {
                Exec(db, """
                    CREATE TABLE updates (
                        name TEXT PRIMARY KEY,
                        hash TEXT NOT NULL,
                        state TEXT NOT NULL CHECK (state IN ('BASE', 'UPDATE', 'PENDING')),
                        applied_utc TEXT NOT NULL,
                        speed_ms INTEGER NOT NULL
                    ) STRICT;
                    CREATE TABLE fx_stats (stat TEXT PRIMARY KEY);
                    CREATE VIEW fx_stats_legacy AS SELECT stat FROM fx_stats;
                    INSERT INTO fx_stats VALUES ('dummy_stat');
                    INSERT INTO updates VALUES ('base/world/fx_stats.sql', '0000000000000000000000000000000000000000', 'BASE', '2026-12-08T00:00:00Z', 1);
                    """);
            }

            var logs = new List<string>();
            using (var db = SqlUpdater.Open(worldPath))
            {
                int first = SqlUpdater.Update(db, "world", log: logs.Add);
                Assert.True(first > 0);
                Assert.Contains(logs, l => l.Contains("reset legacy pre-rebuild schema", StringComparison.Ordinal));
                Assert.Null(Scalar(db, "SELECT name FROM sqlite_master WHERE type = 'view' AND name = 'fx_stats_legacy'"));
                Assert.NotNull(Scalar(db, "SELECT 1 FROM updates WHERE name = 'updates/pending_world/99_exciting_data_driven_full.sql'"));
                Assert.Null(Scalar(db, "SELECT 1 FROM updates WHERE name = 'base/world/fx_stats.sql'"));
                Assert.Null(Scalar(db, "SELECT 1 FROM fx_stats WHERE stat = 'dummy_stat'"));

                logs.Clear();
                int second = SqlUpdater.Update(db, "world", log: logs.Add);
                Assert.Equal(0, second);
                Assert.DoesNotContain(logs, l => l.Contains("reset legacy pre-rebuild schema", StringComparison.Ordinal));
            }
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch { }
        }
    }
}
