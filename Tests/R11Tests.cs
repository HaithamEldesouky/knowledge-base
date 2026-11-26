using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages.Approvals;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>R11: a named Approver who submitted their own change sees it on their queue (it is
/// still their card), but it is stuck — only an admin may decide it. The Index page must show it
/// as waiting for an admin instead of Approve/Reject buttons that would just error.</summary>
public class R11Tests
{
    private static AppUser Account(string username, string role = "Editor") =>
        new() { Username = username, DisplayName = username, PasswordHash = "x", Role = role, CanRead = true, CanWrite = true };

    /// <summary>Nora submits a Solution as an ordinary editor, then is named Solutions' Approver
    /// afterwards — the stuck-on-submitter case (she can't approve her own change). Returns the
    /// pending change.</summary>
    private static async Task<PendingChange> SeedNorasOwnChangeAsync(TestDb t, FakeUser admin, FakeUser nora)
    {
        t.Db.Users.AddRange(Account("root", "Admin"), Account("nora"));
        await t.Db.SaveChangesAsync();
        await new TestServices(t.As(nora), nora).Content.CreateAsync("Solution", new Solution { Title = "Sol", Category = "Net" }, null);
        using (var adminDb = t.As(admin))
            await new TestServices(adminDb, admin).Approvals.SetApproverAsync("Solution", "nora");
        return await t.Db.PendingChanges.SingleAsync();
    }

    [Fact]
    public async Task Nora_sees_her_own_stuck_change_on_her_queue()
    {
        var admin = FakeUser.Admin("Root");
        var nora = FakeUser.Editor("Nora");
        using var t = new TestDb(admin);
        var change = await SeedNorasOwnChangeAsync(t, admin, nora);

        using var noraDb = t.As(nora);
        var approvals = new TestServices(noraDb, nora).Approvals;
        var queue = await approvals.QueueAsync();

        Assert.Contains(queue, c => c.Id == change.Id);
    }

    [Fact]
    public async Task IndexModel_flags_it_as_her_own_change()
    {
        var admin = FakeUser.Admin("Root");
        var nora = FakeUser.Editor("Nora");
        using var t = new TestDb(admin);
        var change = await SeedNorasOwnChangeAsync(t, admin, nora);

        using var noraDb = t.As(nora);
        var approvals = new TestServices(noraDb, nora).Approvals;
        var model = new IndexModel(approvals, nora);

        Assert.True(model.IsOwnChange(change));
    }

    [Fact]
    public async Task IndexModel_does_not_flag_another_approvers_change_as_her_own()
    {
        var admin = FakeUser.Admin("Root");
        var nora = FakeUser.Editor("Nora");
        var eve = FakeUser.Editor("Eve");
        using var t = new TestDb(admin);
        t.Db.Users.AddRange(Account("root", "Admin"), Account("nora"), Account("eve"));
        await t.Db.SaveChangesAsync();
        using (var adminDb = t.As(admin))
            await new TestServices(adminDb, admin).Approvals.SetApproverAsync("Solution", "nora");
        await new TestServices(t.As(eve), eve).Content.CreateAsync("Solution", new Solution { Title = "Sol", Category = "Net" }, null);
        var change = await t.Db.PendingChanges.SingleAsync();

        using var noraDb = t.As(nora);
        var approvals = new TestServices(noraDb, nora).Approvals;
        var model = new IndexModel(approvals, nora);

        Assert.False(model.IsOwnChange(change));
    }
}
