using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>M05: a change whose author is later named the card's Approver is stuck on them —
/// they may not approve their own change — so it must reach the admins' queue and badge, and an
/// admin must be able to decide it.</summary>
public class M05Tests
{
    private static AppUser Account(string username, string role = "Editor") =>
        new() { Username = username, DisplayName = username, PasswordHash = "x", Role = role, CanRead = true, CanWrite = true };

    [Fact]
    public async Task Queue_lists_change_stuck_on_submitter_for_admin_who_can_approve_it()
    {
        var admin = FakeUser.Admin("Root");
        var nora = FakeUser.Editor("Nora");
        using var t = new TestDb(admin);
        t.Db.Users.AddRange(Account("root", "Admin"), Account("nora"));
        await t.Db.SaveChangesAsync();
        await new TestServices(t.As(nora), nora).Content.CreateAsync("Solution", new Solution { Title = "Sol", Category = "Net" }, null);
        await new TestServices(t.Db, admin).Approvals.SetApproverAsync("Solution", "nora");

        using var adminDb = t.As(admin);
        var approvals = new TestServices(adminDb, admin).Approvals;
        var queue = await approvals.QueueAsync();
        var count = await approvals.PendingCountAsync();
        var (ok, error) = await approvals.ApproveAsync(queue.Single().Id);

        Assert.Equal("Solution", queue.Single().TargetType);
        Assert.Equal(1, count);
        Assert.True(ok, error);
        Assert.Equal(PendingStatus.Approved, (await t.Db.PendingChanges.SingleAsync()).Status);
        Assert.Equal(0, await approvals.PendingCountAsync());
    }

    [Fact]
    public async Task Admin_queue_still_hides_named_cards_change_by_someone_else()
    {
        var admin = FakeUser.Admin("Root");
        var eve = FakeUser.Editor("Eve");
        using var t = new TestDb(admin);
        t.Db.Users.AddRange(Account("root", "Admin"), Account("nora"), Account("eve"));
        await t.Db.SaveChangesAsync();
        await new TestServices(t.Db, admin).Approvals.SetApproverAsync("Solution", "nora");
        await new TestServices(t.As(eve), eve).Content.CreateAsync("Solution", new Solution { Title = "Sol", Category = "Net" }, null);

        using var adminDb = t.As(admin);
        var approvals = new TestServices(adminDb, admin).Approvals;

        Assert.Empty(await approvals.QueueAsync());
        Assert.Equal(0, await approvals.PendingCountAsync());
    }
}
