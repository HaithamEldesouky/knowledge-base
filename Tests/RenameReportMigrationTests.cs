using ITKnowledgeBase.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Tests;

/// <summary>The Report → TaskReport migration keeps every row and rewrites each stored type key.</summary>
public class RenameReportMigrationTests
{
    private const string Before = "20261012221051_AddRequestQueue";

    private static AppDbContext Open(SqliteConnection conn) => new(
        new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn)
            .ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning))
            .Options, FakeUser.Admin("Tester"));

    private static void Exec(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static string Scalar(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToString(cmd.ExecuteScalar()) ?? "";
    }

    [Fact]
    public void Migrating_up_keeps_rows_and_rewrites_stored_type_keys()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        using var db = Open(conn);
        db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>().Migrate(Before);

        Exec(conn, "INSERT INTO Reports (Title, Category, ViewCount, CreatedAt, UpdatedAt, IsPublished) VALUES ('Uptime', 'Ops', 0, '2026-01-01', '2026-01-01', 1)");
        Exec(conn, "INSERT INTO ActivityLogs ([When], UserName, Action, EntityType, EntityId, Title) VALUES ('2026-01-01', 'a', 'Created', 'Report', 1, 't')");
        Exec(conn, "INSERT INTO Favorites (Username, ItemType, ItemId, CreatedAt) VALUES ('a', 'Report', 1, '2026-01-01')");
        // Stored smaller-first as "Report:1" < "Script:2"; after the rename "Script:2" < "TaskReport:1".
        Exec(conn, "INSERT INTO Links (FromType, FromId, ToType, ToId, CreatedAt) VALUES ('Report', 1, 'Script', 2, '2026-01-01')");
        Exec(conn, "INSERT INTO PendingChanges (ChangeType, Action, TargetType, TargetId, Title, PayloadJson, SubmittedBy, SubmittedByUsername, SubmittedAt, Status) " +
                   "VALUES ('Link', 'Create', 'Report', 1, 't', '{\"FromType\":\"Report\",\"FromId\":1,\"ToType\":\"Script\",\"ToId\":2}', 'A', 'a', '2026-01-01', 'Pending')");
        Exec(conn, "INSERT INTO Notifications (Username, Text, Url, IsRead, CreatedAt) VALUES ('a', 'm', '/Reports/Details/1', 0, '2026-01-01')");

        db.Database.Migrate();

        Assert.Equal("Uptime", Scalar(conn, "SELECT Title FROM TaskReports"));
        Assert.Equal("TaskReport", Scalar(conn, "SELECT EntityType FROM ActivityLogs"));
        Assert.Equal("TaskReport", Scalar(conn, "SELECT ItemType FROM Favorites"));
        Assert.Equal("TaskReport", Scalar(conn, "SELECT TargetType FROM PendingChanges"));
        Assert.Contains("\"FromType\":\"TaskReport\"", Scalar(conn, "SELECT PayloadJson FROM PendingChanges"));
        Assert.Equal("/TaskReports/Details/1", Scalar(conn, "SELECT Url FROM Notifications"));
        Assert.Equal("Script|2|TaskReport|1", Scalar(conn, "SELECT FromType || '|' || FromId || '|' || ToType || '|' || ToId FROM Links"));
    }
}
