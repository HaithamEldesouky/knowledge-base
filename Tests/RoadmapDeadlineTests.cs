using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Tests;

/// <summary>Roadmap step deadlines: a newcomer's due date is their pairing date plus the step's offset,
/// and a step is overdue once that day has passed without it being ticked.</summary>
public class RoadmapDeadlineTests
{
    private static readonly DateTime Paired = new(2026, 10, 1, 15, 30, 0, DateTimeKind.Utc);

    private static RoadmapItem Step(int? days) => new() { Id = 1, Title = "s", DueOffsetDays = days };

    [Fact]
    public void Due_date_is_the_pairing_day_plus_the_offset()
    {
        Assert.Equal(new DateTime(2026, 10, 8), RoadmapDeadline.DueOn(Step(7), Paired));
        Assert.Null(RoadmapDeadline.DueOn(Step(null), Paired));
        Assert.Null(RoadmapDeadline.DueOn(Step(7), null)); // not paired: no start date
    }

    [Fact]
    public void Overdue_only_after_the_due_day_and_never_when_done()
    {
        var due = new DateTime(2026, 10, 8);
        Assert.False(RoadmapDeadline.IsOverdue(due, false, new DateTime(2026, 10, 8, 23, 59, 0, DateTimeKind.Utc))); // due today
        Assert.True(RoadmapDeadline.IsOverdue(due, false, new DateTime(2026, 10, 9, 0, 1, 0, DateTimeKind.Utc)));
        Assert.False(RoadmapDeadline.IsOverdue(due, true, new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc)));
        Assert.False(RoadmapDeadline.IsOverdue(null, false, DateTime.UtcNow)); // no deadline
    }

    [Fact]
    public void Describe_says_what_the_newcomer_needs_to_know()
    {
        var now = new DateTime(2026, 10, 5, 9, 0, 0, DateTimeKind.Utc);
        Assert.Null(RoadmapDeadline.Describe(Step(null), Paired, false, now));
        Assert.Equal("Due within 7 days of pairing", RoadmapDeadline.Describe(Step(7), null, false, now));
        Assert.Equal("Due within 1 day of pairing", RoadmapDeadline.Describe(Step(1), null, false, now));
        Assert.Equal("Due 08 Oct", RoadmapDeadline.Describe(Step(7), Paired, false, now));
        Assert.Equal("Due today", RoadmapDeadline.Describe(Step(4), Paired, false, now));
        Assert.Equal("Overdue by 2 days (was 03 Oct)", RoadmapDeadline.Describe(Step(2), Paired, false, now));
        Assert.Equal("Done (due 03 Oct)", RoadmapDeadline.Describe(Step(2), Paired, true, now));
    }

    private static async Task<TestRoadmap> ArrangeAsync(TestDb t, DateTime assignedAt, params (string title, int? days)[] steps)
    {
        t.Db.Users.AddRange(
            new AppUser { Username = "mia", DisplayName = "Mia", PasswordHash = "x", IsMentor = true },
            new AppUser { Username = "ned", DisplayName = "Ned", PasswordHash = "x" });
        var order = 0;
        foreach (var (title, days) in steps) t.Db.RoadmapItems.Add(new RoadmapItem { Title = title, SortOrder = ++order, DueOffsetDays = days });
        t.Db.MentorAssignments.Add(new MentorAssignment { NewcomerUsername = "ned", MentorUsername = "mia", AssignedAt = assignedAt });
        await t.Db.SaveChangesAsync();
        return new TestRoadmap(t.Db, FakeUser.Admin("Admin"));
    }

    [Fact]
    public async Task Overdue_counts_unticked_steps_past_their_deadline()
    {
        using var t = new TestDb(FakeUser.Admin("Admin"));
        var kit = await ArrangeAsync(t, DateTime.UtcNow.AddDays(-10), ("late", 3), ("later", 5), ("future", 30), ("none", null));
        var late = await t.Db.RoadmapItems.SingleAsync(i => i.Title == "late");

        Assert.Equal(2, await kit.Plan.OverdueAsync("ned", DateTime.UtcNow));

        await kit.Roadmap.ToggleAsync("ned", late.Id);
        Assert.Equal(1, await kit.Plan.OverdueAsync("ned", DateTime.UtcNow));
    }

    [Fact]
    public async Task A_newcomer_with_no_pairing_has_nothing_overdue()
    {
        using var t = new TestDb(FakeUser.Admin("Admin"));
        t.Db.RoadmapItems.Add(new RoadmapItem { Title = "s", DueOffsetDays = 1 });
        await t.Db.SaveChangesAsync();
        var kit = new TestRoadmap(t.Db, FakeUser.Admin("Admin"));

        Assert.Equal(0, await kit.Plan.OverdueAsync("nobody", DateTime.UtcNow));
        Assert.Null(await kit.Plan.PairedAtAsync("nobody"));
    }

    [Fact]
    public async Task The_mentors_view_carries_the_overdue_count()
    {
        using var t = new TestDb(FakeUser.Admin("Admin"));
        var kit = await ArrangeAsync(t, DateTime.UtcNow.AddDays(-10), ("late", 3), ("future", 30));

        var mentee = Assert.Single(await kit.Mentors.MenteesAsync());
        Assert.Equal(1, mentee.Overdue);
    }

    [Fact]
    public async Task Tailoring_a_step_keeps_its_deadline_and_the_copy_can_change_it()
    {
        using var t = new TestDb(FakeUser.Admin("Admin"));
        var kit = await ArrangeAsync(t, DateTime.UtcNow, ("Learn AD", 5));
        var template = await t.Db.RoadmapItems.SingleAsync();

        var copy = await kit.Roadmap.TailorAsync(template.Id, "ned");
        Assert.Equal(5, copy.DueOffsetDays);

        copy.DueOffsetDays = 14;
        await kit.Roadmap.SaveAsync(copy);
        var steps = await kit.Plan.StepsAsync("ned");
        Assert.Equal(14, Assert.Single(steps).DueOffsetDays);
        Assert.Equal(5, (await t.Db.RoadmapItems.FindAsync(template.Id))!.DueOffsetDays); // the shared one is untouched
    }

    [Fact]
    public async Task Reassigning_a_mentor_keeps_the_original_start_date()
    {
        using var t = new TestDb(FakeUser.Admin("Admin"));
        var start = new DateTime(2026, 9, 1, 8, 0, 0, DateTimeKind.Utc);
        var kit = await ArrangeAsync(t, start, ("s", 3));
        t.Db.Users.Add(new AppUser { Username = "max", DisplayName = "Max", PasswordHash = "x", IsMentor = true });
        await t.Db.SaveChangesAsync();

        await kit.Mentors.AssignAsync("ned", "max");

        var a = await t.Db.MentorAssignments.SingleAsync();
        Assert.Equal("max", a.MentorUsername);
        Assert.Equal(start, a.AssignedAt);
    }

    [Fact]
    public void Migration_gives_the_seeded_template_its_deadlines_and_leaves_other_steps_alone()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn)
                .ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning)).Options,
            FakeUser.Admin("Tester"));
        db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>().Migrate("20261019142428_AddTaskReportOwner");

        void Exec(string sql) { using var c = conn.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); }
        string Scalar(string sql) { using var c = conn.CreateCommand(); c.CommandText = sql; return Convert.ToString(c.ExecuteScalar()) ?? ""; }
        const string cols = "Title, Stage, SortOrder, IsActive, CreatedAt, NewcomerUsername";
        Exec($"INSERT INTO RoadmapItems ({cols}) VALUES ('seeded', 'Foundations', 10, 1, '2026-01-01', NULL)");
        Exec($"INSERT INTO RoadmapItems ({cols}) VALUES ('custom', 'Foundations', 15, 1, '2026-01-01', NULL)");
        Exec($"INSERT INTO RoadmapItems ({cols}) VALUES ('theirs', 'Foundations', 10, 1, '2026-01-01', 'ned')");

        db.Database.Migrate();

        Assert.Equal("2", Scalar("SELECT DueOffsetDays FROM RoadmapItems WHERE Title = 'seeded'"));
        Assert.Equal("", Scalar("SELECT DueOffsetDays FROM RoadmapItems WHERE Title = 'custom'"));
        Assert.Equal("", Scalar("SELECT DueOffsetDays FROM RoadmapItems WHERE Title = 'theirs'"));
    }
}
