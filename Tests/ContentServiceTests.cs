using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace Tests;

// These cover the direct write path, so they run as an admin: a non-admin's save goes to the
// approval queue instead (ApprovalTests).
public class ContentServiceTests
{
    private static ContentService Build(AppDbContext db, FakeUser user) => new TestServices(db, user).Content;

    [Fact]
    public async Task Create_stamps_user_and_logs_activity()
    {
        var user = FakeUser.Admin("Alice");
        using var t = new TestDb(user);
        var sol = new Solution { Title = "New", Category = "Net" };

        await Build(t.Db, user).CreateAsync("Solution", sol, null);

        Assert.True(sol.Id > 0);
        Assert.Equal("Alice", sol.CreatedBy);
        Assert.Equal("Alice", sol.UpdatedBy);
        Assert.True(await t.Db.ActivityLogs.AnyAsync(a => a.Action == "Created" && a.EntityType == "Solution" && a.EntityId == sol.Id));
    }

    [Fact]
    public async Task Update_snapshots_pre_edit_state_then_applies()
    {
        var user = FakeUser.Admin("Bob");
        using var t = new TestDb(user);
        var sol = new Solution { Title = "Before", Category = "Net" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();

        await Build(t.Db, user).UpdateAsync("Solution", sol, s => s.Title = "After", null);

        var rev = await t.Db.Revisions.SingleAsync(r => r.EntityType == "Solution" && r.EntityId == sol.Id);
        Assert.Contains("Before", rev.SnapshotJson);
        var fresh = await t.As(user).Solutions.SingleAsync(s => s.Id == sol.Id);
        Assert.Equal("After", fresh.Title);
        Assert.Equal("Bob", fresh.UpdatedBy);
    }

    [Fact]
    public async Task Delete_removes_row_and_logs()
    {
        var user = FakeUser.Admin("Carol");
        using var t = new TestDb(user);
        var p = new Project { Name = "Gone" };
        t.Db.Projects.Add(p);
        await t.Db.SaveChangesAsync();
        var id = p.Id;

        await Build(t.Db, user).DeleteAsync("Project", p);

        Assert.False(await t.Db.Projects.AnyAsync(x => x.Id == id));
        Assert.True(await t.Db.ActivityLogs.AnyAsync(a => a.Action == "Deleted" && a.EntityId == id && a.Title == "Gone"));
    }

    [Fact]
    public async Task BumpViewCount_increments_by_one()
    {
        var user = FakeUser.Admin("Dan");
        using var t = new TestDb(user);
        var sc = new Script { Title = "S", Code = "echo", ViewCount = 4 };
        t.Db.Scripts.Add(sc);
        await t.Db.SaveChangesAsync();

        await Build(t.Db, user).BumpViewCountAsync<Script>(sc.Id);

        var fresh = await t.As(user).Scripts.SingleAsync(s => s.Id == sc.Id);
        Assert.Equal(5, fresh.ViewCount);
    }
}
