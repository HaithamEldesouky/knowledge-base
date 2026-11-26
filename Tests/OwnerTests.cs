using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using ITKnowledgeBase.Data;

namespace Tests;

/// <summary>An owner is a user's login id or the explicit N/A, and it is mandatory on Projects and Task reports.</summary>
public class OwnerTests
{
    private static AppUser Account(string username, string name) =>
        new() { Username = username, DisplayName = name, PasswordHash = "x", Role = "Editor" };

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("N/A", false)]
    [InlineData("n/a", false)]
    [InlineData("alice", true)]
    public void HasOwner_is_false_for_blank_and_NA(string? owner, bool expected) =>
        Assert.Equal(expected, OwnerRef.HasOwner(owner));

    [Theory]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    [InlineData("n/a", "N/A")]
    [InlineData(" N/A ", "N/A")]
    [InlineData(" alice ", "alice")]
    public void Clean_trims_spells_NA_one_way_and_leaves_blank_blank(string? input, string? expected) =>
        Assert.Equal(expected, OwnerRef.Clean(input));

    [Fact]
    public async Task IsValid_accepts_NA_or_an_existing_user_only()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        t.Db.Users.Add(Account("alice", "Alice"));
        await t.Db.SaveChangesAsync();

        Assert.True(await OwnerRef.IsValidAsync(t.Db, "N/A"));
        Assert.True(await OwnerRef.IsValidAsync(t.Db, "alice"));
        Assert.True(await OwnerRef.IsValidAsync(t.Db, "ALICE"));
        Assert.False(await OwnerRef.IsValidAsync(t.Db, "ghost"));
        Assert.False(await OwnerRef.IsValidAsync(t.Db, ""));
        Assert.False(await OwnerRef.IsValidAsync(t.Db, null));
    }

    [Fact]
    public async Task Display_shows_the_name_or_NA()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        t.Db.Users.Add(Account("alice", "Alice Smith"));
        await t.Db.SaveChangesAsync();

        Assert.Equal("Alice Smith", await OwnerRef.DisplayAsync(t.Db, "alice"));
        Assert.Equal("N/A", await OwnerRef.DisplayAsync(t.Db, "N/A"));
        Assert.Equal("N/A", await OwnerRef.DisplayAsync(t.Db, null));
        Assert.Equal("ghost", await OwnerRef.DisplayAsync(t.Db, "ghost"));
    }

    [Fact]
    public void Owner_is_mandatory_on_project_and_task_report()
    {
        Assert.NotEmpty(Validate(new Project { Name = "P", Summary = "s", HowToUseHtml = "<p>x</p>", OwnerUsername = null }));
        Assert.Empty(Validate(new Project { Name = "P", Summary = "s", HowToUseHtml = "<p>x</p>", OwnerUsername = "N/A" }));
        Assert.NotEmpty(Validate(new TaskReport { Title = "T", Category = "C", Summary = "s", ContentHtml = "<p>x</p>", OwnerUsername = "" }));
        Assert.Empty(Validate(new TaskReport { Title = "T", Category = "C", Summary = "s", ContentHtml = "<p>x</p>", OwnerUsername = "alice" }));
    }

    private static List<System.ComponentModel.DataAnnotations.ValidationResult> Validate(object m)
    {
        var r = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
        System.ComponentModel.DataAnnotations.Validator.TryValidateObject(m, new System.ComponentModel.DataAnnotations.ValidationContext(m), r, true);
        return r;
    }

    [Fact]
    public void Migration_gives_every_existing_project_and_task_report_an_owner()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn)
                .ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning)).Options,
            FakeUser.Admin("Tester"));
        db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>().Migrate("20261019140320_RenameReportToTaskReport");

        void Exec(string sql) { using var c = conn.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); }
        string Scalar(string sql) { using var c = conn.CreateCommand(); c.CommandText = sql; return Convert.ToString(c.ExecuteScalar()) ?? ""; }

        Exec("INSERT INTO Users (Username, DisplayName, PasswordHash, Role, CanRead, CanWrite, CanDelete, IsMentor, MustChangePassword, CreatedAt) VALUES ('alice', 'Alice Smith', 'x', 'Editor', 1, 1, 1, 0, 0, '2026-01-01')");
        // Projects: no owner, blank owner, an owner whose account is gone, and a real owner.
        foreach (var (name, owner) in new[] { ("NoOwner", "NULL"), ("Blank", "''"), ("Gone", "'ghost'"), ("Real", "'alice'") })
            Exec($"INSERT INTO Projects (Name, ViewCount, CreatedAt, UpdatedAt, IsPublished, OwnerUsername) VALUES ('{name}', 0, '2026-01-01', '2026-01-01', 1, {owner})");
        // Task reports: created by login id, by display name, by someone unknown, by no one.
        foreach (var (title, by) in new[] { ("ById", "'alice'"), ("ByName", "'Alice Smith'"), ("ByUnknown", "'System'"), ("ByNobody", "NULL") })
            Exec($"INSERT INTO TaskReports (Title, Category, ViewCount, CreatedAt, UpdatedAt, IsPublished, CreatedBy) VALUES ('{title}', 'C', 0, '2026-01-01', '2026-01-01', 1, {by})");

        db.Database.Migrate();

        Assert.Equal("N/A", Scalar("SELECT OwnerUsername FROM Projects WHERE Name = 'NoOwner'"));
        Assert.Equal("N/A", Scalar("SELECT OwnerUsername FROM Projects WHERE Name = 'Blank'"));
        Assert.Equal("N/A", Scalar("SELECT OwnerUsername FROM Projects WHERE Name = 'Gone'"));
        Assert.Equal("alice", Scalar("SELECT OwnerUsername FROM Projects WHERE Name = 'Real'"));
        Assert.Equal("alice", Scalar("SELECT OwnerUsername FROM TaskReports WHERE Title = 'ById'"));
        Assert.Equal("alice", Scalar("SELECT OwnerUsername FROM TaskReports WHERE Title = 'ByName'"));
        Assert.Equal("N/A", Scalar("SELECT OwnerUsername FROM TaskReports WHERE Title = 'ByUnknown'"));
        Assert.Equal("N/A", Scalar("SELECT OwnerUsername FROM TaskReports WHERE Title = 'ByNobody'"));
    }
}
