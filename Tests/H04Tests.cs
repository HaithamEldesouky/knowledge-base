using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>H04: two approvers deciding the same change at the same moment decide it once. Each
/// approver's context loads the change while it is still pending, as two open queue pages do; the
/// second decision must lose with "already decided" instead of publishing or notifying again.</summary>
public class H04Tests
{
    private static async Task<int> QueueCreateAsync(TestDb t, IUserContext editor)
    {
        await new TestServices(t.Db, editor).Content
            .CreateAsync("Solution", new Solution { Title = "Proposed", Category = "Net", Summary = "s" }, null);
        return (await t.Db.PendingChanges.SingleAsync()).Id;
    }

    [Fact]
    public async Task Approve_twice_at_once_publishes_once()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var changeId = await QueueCreateAsync(t, editor);
        using var firstDb = t.As(admin);
        using var secondDb = t.As(admin);
        await firstDb.PendingChanges.FindAsync(changeId);
        await secondDb.PendingChanges.FindAsync(changeId);

        var first = await new TestServices(firstDb, admin).Approvals.ApproveAsync(changeId);
        var second = await new TestServices(secondDb, admin).Approvals.ApproveAsync(changeId);

        Assert.True(first.ok, first.error);
        Assert.False(second.ok);
        Assert.Equal("That change was already approved.", second.error);
        Assert.Equal(1, await t.As(admin).Solutions.CountAsync(s => s.Title == "Proposed"));
    }

    [Fact]
    public async Task Reject_after_a_concurrent_approve_is_refused_and_keeps_the_approval()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var changeId = await QueueCreateAsync(t, editor);
        using var approverDb = t.As(admin);
        using var rejecterDb = t.As(admin);
        await approverDb.PendingChanges.FindAsync(changeId);
        await rejecterDb.PendingChanges.FindAsync(changeId);

        var approved = await new TestServices(approverDb, admin).Approvals.ApproveAsync(changeId);
        var rejected = await new TestServices(rejecterDb, admin).Approvals.RejectAsync(changeId, "Duplicate");

        Assert.True(approved.ok, approved.error);
        Assert.False(rejected.ok);
        Assert.Equal("That change was already approved.", rejected.error);
        var change = await t.As(admin).PendingChanges.SingleAsync();
        Assert.Equal(PendingStatus.Approved, change.Status);
        Assert.Null(change.Reason);
    }

    [Fact]
    public async Task Approve_after_a_concurrent_reject_is_refused_and_publishes_nothing()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var changeId = await QueueCreateAsync(t, editor);
        using var rejecterDb = t.As(admin);
        using var approverDb = t.As(admin);
        await rejecterDb.PendingChanges.FindAsync(changeId);
        await approverDb.PendingChanges.FindAsync(changeId);

        var rejected = await new TestServices(rejecterDb, admin).Approvals.RejectAsync(changeId, "Duplicate");
        var approved = await new TestServices(approverDb, admin).Approvals.ApproveAsync(changeId);

        Assert.True(rejected.ok, rejected.error);
        Assert.False(approved.ok);
        Assert.Equal("That change was already rejected.", approved.error);
        Assert.False(await t.As(admin).Solutions.IgnoreQueryFilters().AnyAsync(s => s.Title == "Proposed"));
    }
}
