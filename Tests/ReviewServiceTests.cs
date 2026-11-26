using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace Tests;

// The content audit: the staleness rule, the review period, and Mark as reviewed.
public class ReviewServiceTests
{
    private static readonly DateTime Now = new(2026, 10, 19, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void IsStale_uses_the_later_of_edit_and_review()
    {
        var old = Now.AddMonths(-4);
        var recent = Now.AddMonths(-1);

        Assert.True(ReviewService.IsStale(old, null, 3, Now));
        Assert.True(ReviewService.IsStale(old, old.AddDays(-10), 3, Now));
        Assert.False(ReviewService.IsStale(old, recent, 3, Now));
        Assert.False(ReviewService.IsStale(recent, old, 3, Now));
        Assert.False(ReviewService.IsStale(old, null, 6, Now));
    }

    [Fact]
    public async Task StaleAsync_follows_the_review_period()
    {
        var user = FakeUser.Admin("Alice");
        using var t = new TestDb(user);
        var sol = new Solution { Title = "Old fix", Category = "Net", UpdatedAt = DateTime.UtcNow.AddMonths(-4) };
        t.Db.Solutions.Add(sol);
        t.Db.Solutions.Add(new Solution { Title = "Fresh fix", Category = "Net", UpdatedAt = DateTime.UtcNow.AddDays(-5) });
        await t.Db.SaveChangesAsync();
        var reviews = new ReviewService(t.Db);

        var atThree = await reviews.StaleAsync();
        await reviews.SetPeriodAsync(6);
        var atSix = await reviews.StaleAsync();

        Assert.Equal(new[] { "Old fix" }, atThree.Select(i => i.Title));
        Assert.Empty(atSix);
        Assert.Equal(6, await reviews.PeriodMonthsAsync());
    }

    [Fact]
    public async Task SetPeriodAsync_refuses_out_of_range()
    {
        var user = FakeUser.Admin("Alice");
        using var t = new TestDb(user);
        var reviews = new ReviewService(t.Db);

        await Assert.ThrowsAsync<InvalidOperationException>(() => reviews.SetPeriodAsync(0));

        Assert.Equal(3, await reviews.PeriodMonthsAsync());
    }

    [Fact]
    public async Task MarkReviewedAsync_removes_item_without_editing_it()
    {
        var user = FakeUser.Editor("Bob");
        using var t = new TestDb(user);
        var edited = DateTime.UtcNow.AddMonths(-5);
        var sol = new Solution { Title = "Old fix", Category = "Net", UpdatedAt = edited, UpdatedBy = "carol" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        var reviews = new ReviewService(t.Db);

        Assert.True(await reviews.MarkReviewedAsync("Solution", sol.Id, user));

        Assert.Empty(await reviews.StaleAsync());
        var fresh = await t.As(user).Solutions.IgnoreQueryFilters().SingleAsync(s => s.Id == sol.Id);
        Assert.Equal(edited, fresh.UpdatedAt, TimeSpan.FromSeconds(1));
        Assert.Equal("carol", fresh.UpdatedBy);
        Assert.NotNull(fresh.LastReviewedAt);
        Assert.False(await t.Db.Revisions.AnyAsync());
        Assert.False(await t.Db.PendingChanges.AnyAsync());
    }

    [Fact]
    public async Task MarkReviewedAsync_refuses_a_project_the_user_cannot_edit()
    {
        var bob = FakeUser.Editor("Bob");
        using var t = new TestDb(bob);
        var project = new Project { Name = "Portal", OwnerUsername = "carol", UpdatedAt = DateTime.UtcNow.AddMonths(-5) };
        t.Db.Projects.Add(project);
        await t.Db.SaveChangesAsync();
        var reviews = new ReviewService(t.Db);

        await Assert.ThrowsAsync<InvalidOperationException>(() => reviews.MarkReviewedAsync("Project", project.Id, bob));
        Assert.True(await reviews.MarkReviewedAsync("Project", project.Id, FakeUser.Editor("Carol")));

        var fresh = await t.As(bob).Projects.IgnoreQueryFilters().SingleAsync(p => p.Id == project.Id);
        Assert.NotNull(fresh.LastReviewedAt);
    }

    [Fact]
    public async Task MarkReviewedAsync_leaves_a_refused_project_unreviewed()
    {
        var bob = FakeUser.Editor("Bob");
        using var t = new TestDb(bob);
        var project = new Project { Name = "Portal", OwnerUsername = "carol", UpdatedAt = DateTime.UtcNow.AddMonths(-5) };
        t.Db.Projects.Add(project);
        await t.Db.SaveChangesAsync();
        var reviews = new ReviewService(t.Db);

        await Assert.ThrowsAsync<InvalidOperationException>(() => reviews.MarkReviewedAsync("Project", project.Id, bob));

        var fresh = await t.As(bob).Projects.IgnoreQueryFilters().SingleAsync(p => p.Id == project.Id);
        Assert.Null(fresh.LastReviewedAt);
    }

    [Fact]
    public async Task Editing_an_item_removes_it_from_the_audit()
    {
        var user = FakeUser.Admin("Alice");
        using var t = new TestDb(user);
        var sol = new Solution { Title = "Old fix", Category = "Net", UpdatedAt = DateTime.UtcNow.AddMonths(-4) };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        var reviews = new ReviewService(t.Db);
        Assert.Single(await reviews.StaleAsync());

        await new TestServices(t.Db, user).Content.UpdateAsync("Solution", sol, s => ((Solution)s).Summary = "Checked", null);

        Assert.Empty(await reviews.StaleAsync());
    }

    [Fact]
    public async Task StaleAsync_shows_owner_or_NA()
    {
        var user = FakeUser.Admin("Alice");
        using var t = new TestDb(user);
        var old = DateTime.UtcNow.AddMonths(-4);
        t.Db.Users.Add(new AppUser { Username = "olive", DisplayName = "Olive Owner", PasswordHash = "x" });
        t.Db.Projects.Add(new Project { Name = "Owned", OwnerUsername = "olive", UpdatedAt = old });
        t.Db.TaskReports.Add(new TaskReport { Title = "Unowned", OwnerUsername = OwnerRef.NA, UpdatedAt = old });
        t.Db.Scripts.Add(new Script { Title = "No owner field", UpdatedAt = old });
        await t.Db.SaveChangesAsync();

        var items = (await new ReviewService(t.Db).StaleAsync()).ToDictionary(i => i.Title);

        Assert.Equal("Olive Owner", items["Owned"].Owner);
        Assert.Equal("olive", items["Owned"].OwnerUsername);
        Assert.Equal(OwnerRef.NA, items["Unowned"].Owner);
        Assert.Equal(OwnerRef.NA, items["No owner field"].Owner);
    }
}
