using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages.Account;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>A card's Approver (ADR 0007): any admin by default, or one named user who alone
/// decides that card's changes, sees only them, and writes on it directly.</summary>
public class CardApproverTests
{
    private static AppUser Account(string username, string role = "Editor") =>
        new() { Username = username, DisplayName = username, PasswordHash = "x", Role = role, CanRead = true, CanWrite = true };

    /// <summary>A DB with an admin "root", editors "nora" (the named Approver of Solutions) and "eve".</summary>
    private static async Task<TestDb> SetupAsync(FakeUser admin)
    {
        var t = new TestDb(admin);
        t.Db.Users.AddRange(Account("root", "Admin"), Account("nora"), Account("eve"));
        await t.Db.SaveChangesAsync();
        await new TestServices(t.Db, admin).Approvals.SetApproverAsync("Solution", "nora");
        return t;
    }

    [Fact]
    public async Task Named_approver_sees_and_approves_only_their_cards_changes()
    {
        var admin = FakeUser.Admin("Root");
        var eve = FakeUser.Editor("Eve");
        var nora = FakeUser.Editor("Nora");
        using var t = await SetupAsync(admin);
        await new TestServices(t.As(eve), eve).Content.CreateAsync("Solution", new Solution { Title = "Sol", Category = "Net" }, null);
        await new TestServices(t.As(eve), eve).Content.CreateAsync("Script", new Script { Title = "Scr" }, null);

        using var noraDb = t.As(nora);
        var approvals = new TestServices(noraDb, nora).Approvals;
        var queue = await approvals.QueueAsync();
        var (ok, error) = await approvals.ApproveAsync(queue.Single().Id);

        Assert.Equal("Solution", queue.Single().TargetType);
        Assert.True(ok, error);
        Assert.Equal("Eve", (await t.As(admin).Solutions.SingleAsync(s => s.Title == "Sol")).CreatedBy);
        Assert.True(await approvals.IsApproverAsync());
        Assert.Equal(0, await approvals.PendingCountAsync());
    }

    [Fact]
    public async Task Admin_is_locked_out_of_a_card_that_names_someone_else()
    {
        var admin = FakeUser.Admin("Root");
        var eve = FakeUser.Editor("Eve");
        using var t = await SetupAsync(admin);
        await new TestServices(t.As(eve), eve).Content.CreateAsync("Solution", new Solution { Title = "Sol", Category = "Net" }, null);
        var changeId = (await t.Db.PendingChanges.SingleAsync()).Id;

        using var adminDb = t.As(admin);
        var approvals = new TestServices(adminDb, admin).Approvals;
        var (approved, _) = await approvals.ApproveAsync(changeId);
        var (rejected, _) = await approvals.RejectAsync(changeId, "no");

        Assert.False(approved);
        Assert.False(rejected);
        Assert.Empty(await approvals.QueueAsync());
        Assert.Equal(PendingStatus.Pending, (await t.Db.PendingChanges.SingleAsync()).Status);
    }

    [Fact]
    public async Task Named_approvers_own_write_on_their_card_applies_directly()
    {
        var admin = FakeUser.Admin("Root");
        var nora = FakeUser.Editor("Nora");
        using var t = await SetupAsync(admin);
        var content = new TestServices(t.As(nora), nora).Content;

        var onTheirCard = await content.CreateAsync("Solution", new Solution { Title = "Mine", Category = "Net" }, null);
        var elsewhere = await content.CreateAsync("Script", new Script { Title = "Other" }, null);

        Assert.Equal(SaveOutcome.Applied, onTheirCard);
        Assert.Equal(SaveOutcome.PendingApproval, elsewhere);
        Assert.Equal("Script", (await t.Db.PendingChanges.SingleAsync()).TargetType);
    }

    [Fact]
    public async Task Admin_writes_still_apply_directly_on_a_named_card()
    {
        var admin = FakeUser.Admin("Root");
        using var t = await SetupAsync(admin);

        var outcome = await new TestServices(t.Db, admin).Content
            .CreateAsync("Solution", new Solution { Title = "Root's", Category = "Net" }, null);

        Assert.Equal(SaveOutcome.Applied, outcome);
    }

    [Fact]
    public async Task Submission_notifies_the_named_approver_not_the_admins()
    {
        var admin = FakeUser.Admin("Root");
        var eve = FakeUser.Editor("Eve");
        using var t = await SetupAsync(admin);

        await new TestServices(t.As(eve), eve).Content.CreateAsync("Solution", new Solution { Title = "Sol", Category = "Net" }, null);

        Assert.Equal(new[] { "nora" }, await t.Db.Notifications.Select(n => n.Username).ToListAsync());
    }

    [Fact]
    public async Task Deleting_the_named_approver_hands_the_card_back_to_any_admin()
    {
        var admin = FakeUser.Admin("Root");
        var eve = FakeUser.Editor("Eve");
        using var t = await SetupAsync(admin);
        await new TestServices(t.As(eve), eve).Content.CreateAsync("Solution", new Solution { Title = "Sol", Category = "Net" }, null);
        var changeId = (await t.Db.PendingChanges.SingleAsync()).Id;

        var deleted = await new UserDeletionService(t.Db, admin, new TestRoadmap(t.Db, admin).Roadmap).DeleteAsync("nora");

        Assert.True(deleted.Deleted, deleted.Error);
        using var adminDb = t.As(admin);
        var approvals = new TestServices(adminDb, admin).Approvals;
        Assert.Null(await approvals.ApproverOfAsync("Solution"));
        var (ok, error) = await approvals.ApproveAsync(changeId);
        Assert.True(ok, error);
    }

    [Fact]
    public async Task A_link_applies_directly_only_when_the_user_decides_both_cards()
    {
        var admin = FakeUser.Admin("Root");
        var nora = FakeUser.Editor("Nora");
        using var t = await SetupAsync(admin);
        await new TestServices(t.Db, admin).Approvals.SetApproverAsync("Script", "nora");
        var approvals = new TestServices(t.As(nora), nora).Approvals;

        Assert.Null(await approvals.LinkApprovalCardAsync("Solution", "Script"));
        Assert.Equal("Project", await approvals.LinkApprovalCardAsync("Solution", "Project"));
        Assert.Equal("Project", await approvals.LinkApprovalCardAsync("Project", "Solution"));
    }

    [Fact]
    public async Task A_named_approver_cannot_approve_their_own_earlier_submission()
    {
        var admin = FakeUser.Admin("Root");
        var eve = FakeUser.Editor("Eve");
        using var t = await SetupAsync(admin);
        await new TestServices(t.As(eve), eve).Content.CreateAsync("Solution", new Solution { Title = "Sol", Category = "Net" }, null);
        var changeId = (await t.Db.PendingChanges.SingleAsync()).Id;
        await new TestServices(t.Db, admin).Approvals.SetApproverAsync("Solution", "eve");

        var (ok, _) = await new TestServices(t.As(eve), eve).Approvals.ApproveAsync(changeId);

        Assert.False(ok);
        Assert.Equal(PendingStatus.Pending, (await t.Db.PendingChanges.SingleAsync()).Status);
    }

    [Fact]
    public async Task An_admin_can_decide_a_change_stuck_on_its_submitter_being_named_approver()
    {
        var admin = FakeUser.Admin("Root");
        var eve = FakeUser.Editor("Eve");
        using var t = await SetupAsync(admin);
        await new TestServices(t.As(eve), eve).Content.CreateAsync("Solution", new Solution { Title = "Sol", Category = "Net" }, null);
        var changeId = (await t.Db.PendingChanges.SingleAsync()).Id;
        var approvals = new TestServices(t.Db, admin).Approvals;
        await approvals.SetApproverAsync("Solution", "eve");

        var (ok, error) = await approvals.RejectAsync(changeId, "Not needed");

        Assert.True(ok, error);
        Assert.Equal(PendingStatus.Rejected, (await t.Db.PendingChanges.SingleAsync()).Status);
    }

    [Fact]
    public async Task A_link_submission_does_not_supersede_another_pending_change_on_the_card()
    {
        var admin = FakeUser.Admin("Root");
        var eve = FakeUser.Editor("Eve");
        using var t = await SetupAsync(admin);
        var approvals = new TestServices(t.As(eve), eve).Approvals;

        var edit = await approvals.SubmitAsync("Solution", "Update", "Solution", 5, "Sol", new { Title = "Sol" });
        var link = await approvals.SubmitAsync("Link", "Create", "Solution", 5, "Sol", new { ToId = 7 });

        Assert.Equal(PendingStatus.Pending, (await t.Db.PendingChanges.SingleAsync(c => c.Id == edit.Id)).Status);
        Assert.Equal(PendingStatus.Pending, (await t.Db.PendingChanges.SingleAsync(c => c.Id == link.Id)).Status);
    }

    [Fact]
    public async Task A_user_without_write_cannot_be_named_approver()
    {
        var admin = FakeUser.Admin("Root");
        using var t = await SetupAsync(admin);
        t.Db.Users.Add(new AppUser { Username = "vic", DisplayName = "vic", PasswordHash = "x", Role = "Viewer", CanRead = true });
        await t.Db.SaveChangesAsync();
        var approvals = new TestServices(t.Db, admin).Approvals;

        await Assert.ThrowsAsync<InvalidOperationException>(() => approvals.SetApproverAsync("Script", "vic"));
        Assert.Null(await approvals.ApproverOfAsync("Script"));
    }

    [Fact]
    public async Task Clearing_the_approver_returns_the_card_to_any_admin()
    {
        var admin = FakeUser.Admin("Root");
        using var t = await SetupAsync(admin);
        var approvals = new TestServices(t.Db, admin).Approvals;

        await approvals.SetApproverAsync("Solution", "");

        Assert.Null(await approvals.ApproverOfAsync("Solution"));
        Assert.True(await approvals.CanDecideAsync("Solution"));
    }

    private sealed class NoTempDataStore : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    /// <summary>#345: an Approver who loses Read on Account & settings → Users must not keep the
    /// card, or its changes would wait for nobody (admins are locked out of it).</summary>
    [Fact]
    public async Task Losing_read_returns_the_approvers_card_to_any_admin()
    {
        var admin = FakeUser.Admin("Root");
        using var t = await SetupAsync(admin);
        var context = new PageContext { HttpContext = new DefaultHttpContext() };
        var page = new SettingsModel(t.Db, admin, null!, null!, null!, null!, null!)
        {
            PageContext = context,
            TempData = new TempDataDictionary(context.HttpContext, new NoTempDataStore())
        };

        await page.OnPostSetCapabilitiesAsync("nora", null, isAdmin: false,
            canRead: false, canWrite: true, canDelete: false, isMentor: false);

        var approvals = new TestServices(t.Db, admin).Approvals;
        Assert.Null(await approvals.ApproverOfAsync("Solution"));
        Assert.True(await approvals.CanDecideAsync("Solution"));
        Assert.Contains("no longer approve", (string)page.TempData["Msg"]!);
    }

    [Fact]
    public async Task Keeping_read_and_write_leaves_the_approver_in_place()
    {
        var admin = FakeUser.Admin("Root");
        using var t = await SetupAsync(admin);
        var context = new PageContext { HttpContext = new DefaultHttpContext() };
        var page = new SettingsModel(t.Db, admin, null!, null!, null!, null!, null!)
        {
            PageContext = context,
            TempData = new TempDataDictionary(context.HttpContext, new NoTempDataStore())
        };

        await page.OnPostSetCapabilitiesAsync("nora", null, isAdmin: false,
            canRead: true, canWrite: true, canDelete: true, isMentor: false);

        Assert.Equal("nora", await new TestServices(t.Db, admin).Approvals.ApproverOfAsync("Solution"));
    }
}
