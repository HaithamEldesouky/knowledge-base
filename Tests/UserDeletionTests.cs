using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>Deleting an account must not rewrite the past: everything the person wrote keeps their
/// name, so version histories read exactly the same afterwards. Only what is purely theirs goes.</summary>
public class UserDeletionTests
{
    private static UserDeletionService Deletions(TestDb t, IUserContext admin) =>
        new(t.Db, admin, new TestRoadmap(t.Db, admin).Roadmap);

    private static AppUser Account(string username, string display, string role = "Editor") =>
        new() { Username = username, DisplayName = display, PasswordHash = "x", Role = role, CanRead = true, CanWrite = true };

    [Fact]
    public async Task Everything_the_deleted_user_wrote_keeps_their_name()
    {
        var alice = FakeUser.Admin("Alice");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(alice);
        t.Db.Users.AddRange(Account("alice", "Alice", "Admin"), Account("root", "Root", "Admin"));
        await t.Db.SaveChangesAsync();

        var sol = new Solution { Title = "First", Category = "Net" };
        await new TestServices(t.Db, alice).Content.CreateAsync("Solution", sol, null);
        await new TestServices(t.Db, FakeUser.Admin("Bob")).Content.UpdateAsync("Solution", sol, s => s.Title = "Second", null);
        var before = await new RevisionService(t.Db).VersionsAsync("Solution", sol);

        Assert.True((await Deletions(t, admin).DeleteAsync("alice")).Deleted);

        var after = await new RevisionService(t.Db).VersionsAsync("Solution", await t.Db.Solutions.SingleAsync());
        Assert.Equal(before.Select(v => (v.Number, v.SavedBy)), after.Select(v => (v.Number, v.SavedBy)));
        Assert.Equal("Alice", after.Single(v => v.Number == 1).SavedBy);
        Assert.Equal("Alice", (await t.Db.Solutions.SingleAsync()).CreatedBy);
    }

    [Fact]
    public async Task Their_content_comments_and_audit_trail_all_survive()
    {
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(admin);
        t.Db.Users.AddRange(Account("alice", "Alice"), Account("root", "Root", "Admin"));
        t.Db.Solutions.Add(new Solution { Title = "Kept", Category = "Net", CreatedBy = "Alice", UpdatedBy = "Alice" });
        t.Db.Comments.Add(new Comment { ItemType = "Solution", ItemId = 1, Author = "Alice", Body = "note" });
        t.Db.ActivityLogs.Add(new ActivityLog { Action = "Created", EntityType = "Solution", EntityId = 1, UserName = "Alice" });
        await t.Db.SaveChangesAsync();

        await Deletions(t, admin).DeleteAsync("alice");

        Assert.Equal("Alice", (await t.Db.Solutions.SingleAsync()).UpdatedBy);
        Assert.Equal("Alice", (await t.Db.Comments.SingleAsync()).Author);
        Assert.Equal("Alice", (await t.Db.ActivityLogs.SingleAsync()).UserName);
    }

    [Fact]
    public async Task Only_what_is_personal_goes_with_the_account()
    {
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(admin);
        t.Db.Users.AddRange(Account("alice", "Alice"), Account("root", "Root", "Admin"));
        var project = new Project { Name = "Portal", OwnerUsername = "root" };
        t.Db.Projects.Add(project);
        t.Db.Favorites.Add(new Favorite { Username = "alice", ItemType = "Solution", ItemId = 1 });
        t.Db.Notifications.Add(new Notification { Username = "alice", Text = "hi", Url = "/" });
        t.Db.UserLists.Add(new UserList { Username = "alice", Name = "Mine" });
        await t.Db.SaveChangesAsync();
        t.Db.ProjectEditors.Add(new ProjectEditor { ProjectId = project.Id, Username = "alice" });
        await t.Db.SaveChangesAsync();

        await Deletions(t, admin).DeleteAsync("alice");

        Assert.False(await t.Db.Users.AnyAsync(u => u.Username == "alice"));
        Assert.False(await t.Db.Favorites.AnyAsync());
        Assert.False(await t.Db.Notifications.AnyAsync());
        Assert.False(await t.Db.UserLists.AnyAsync());
        Assert.False(await t.Db.ProjectEditors.AnyAsync());
        Assert.True(await t.Db.Projects.AnyAsync(p => p.Name == "Portal"));
    }

    [Fact]
    public async Task Their_roadmap_goes_but_the_shared_template_stays()
    {
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(admin);
        t.Db.Users.AddRange(
            Account("root", "Root", "Admin"),
            new AppUser { Username = "mia", DisplayName = "Mia", PasswordHash = "x", IsMentor = true },
            Account("ned", "Ned"));
        var shared = new RoadmapItem { Title = "Get a laptop", SortOrder = 1 };
        t.Db.RoadmapItems.Add(shared);
        await t.Db.SaveChangesAsync();
        var kit = new TestRoadmap(t.Db, admin);
        await kit.Mentors.AssignAsync("ned", "mia");
        await kit.Roadmap.SaveAsync(new RoadmapItem { Title = "Ned only", SortOrder = 2, NewcomerUsername = "ned" });
        await kit.Roadmap.ToggleAsync("ned", shared.Id, "ned");

        await Deletions(t, admin).DeleteAsync("ned");

        Assert.Equal(new[] { "Get a laptop" }, (await t.Db.RoadmapItems.Select(i => i.Title).ToListAsync()));
        Assert.False(await t.Db.RoadmapProgress.AnyAsync());
        Assert.False(await t.Db.MentorAssignments.AnyAsync());
    }

    [Fact]
    public async Task What_they_owned_becomes_NA_and_is_named_back_so_an_admin_can_reassign_it()
    {
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(admin);
        t.Db.Users.AddRange(Account("alice", "Alice"), Account("bob", "Bob"), Account("root", "Root", "Admin"));
        t.Db.Projects.AddRange(new Project { Name = "Portal", OwnerUsername = "alice" }, new Project { Name = "Wiki", OwnerUsername = "bob" });
        t.Db.TaskReports.AddRange(
            new TaskReport { Title = "Weekly backup", Category = "Backup", OwnerUsername = "alice", CreatedBy = "Alice", UpdatedBy = "Alice" },
            new TaskReport { Title = "Licences", Category = "Audit", OwnerUsername = "bob" });
        await t.Db.SaveChangesAsync();

        var result = await Deletions(t, admin).DeleteAsync("alice");

        Assert.True(result.Deleted);
        Assert.Equal(new[] { "Portal", "Weekly backup" }, result.NowUnowned);
        Assert.Equal("N/A", (await t.Db.Projects.SingleAsync(p => p.Name == "Portal")).OwnerUsername);
        Assert.Equal("bob", (await t.Db.Projects.SingleAsync(p => p.Name == "Wiki")).OwnerUsername);
        var report = await t.Db.TaskReports.SingleAsync(r => r.Title == "Weekly backup");
        Assert.Equal("N/A", report.OwnerUsername);
        Assert.Equal("Alice", report.CreatedBy); // who wrote it is not rewritten
        Assert.Equal("bob", (await t.Db.TaskReports.SingleAsync(r => r.Title == "Licences")).OwnerUsername);
    }

    [Fact]
    public async Task The_last_admin_and_your_own_account_are_refused()
    {
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(admin);
        t.Db.Users.AddRange(Account("root", "Root", "Admin"), Account("alice", "Alice"));
        await t.Db.SaveChangesAsync();

        Assert.False((await Deletions(t, admin).DeleteAsync("root")).Deleted);
        Assert.Equal("You cannot delete your own account.", (await Deletions(t, admin).DeleteAsync("root")).Error);

        t.Db.Users.Add(Account("sam", "Sam", "Admin"));
        await t.Db.SaveChangesAsync();
        Assert.False((await Deletions(t, admin).DeleteAsync("nobody")).Deleted);
        Assert.True((await Deletions(t, admin).DeleteAsync("sam")).Deleted);
    }

    [Fact]
    public async Task A_non_admin_cannot_delete_anyone()
    {
        var eve = FakeUser.Editor("Eve");
        using var t = new TestDb(eve);
        t.Db.Users.AddRange(Account("eve", "Eve"), Account("alice", "Alice"));
        await t.Db.SaveChangesAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => Deletions(t, eve).DeleteAsync("alice"));
    }
}
