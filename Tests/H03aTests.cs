using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>H03a: a submission supersedes only a pending change of the same kind. An item edit
/// or delete replaces an older item edit or delete; notes, links and attachments never replace
/// anything and are never replaced.</summary>
public class H03aTests
{
    private static async Task<Solution> SeedSolutionAsync(TestDb t)
    {
        var sol = new Solution { Title = "Live", Category = "Net", Summary = "as published" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        return sol;
    }

    private static async Task<string> StatusAsync(TestDb t, int id)
        => (await t.Db.PendingChanges.SingleAsync(c => c.Id == id)).Status;

    [Fact]
    public async Task Two_links_on_one_card_both_stay_pending()
    {
        var eve = FakeUser.Editor("Eve");
        using var t = new TestDb(eve);
        var sol = await SeedSolutionAsync(t);
        var approvals = new TestServices(t.Db, eve).Approvals;

        var first = await approvals.SubmitAsync("Link", "Create", "Solution", sol.Id, "Live", new { ToId = 7 });
        var second = await approvals.SubmitAsync("Link", "Create", "Solution", sol.Id, "Live", new { ToId = 8 });

        Assert.Equal(PendingStatus.Pending, await StatusAsync(t, first.Id));
        Assert.Equal(PendingStatus.Pending, await StatusAsync(t, second.Id));
    }

    [Fact]
    public async Task Two_uploads_on_one_card_both_stay_pending()
    {
        var eve = FakeUser.Editor("Eve");
        using var t = new TestDb(eve);
        var sol = await SeedSolutionAsync(t);
        var approvals = new TestServices(t.Db, eve).Approvals;

        var first = await approvals.SubmitAsync("Attachment", "Create", "Solution", sol.Id, "a.txt", new { FileName = "a.txt" });
        var second = await approvals.SubmitAsync("Attachment", "Create", "Solution", sol.Id, "b.txt", new { FileName = "b.txt" });

        Assert.Equal(PendingStatus.Pending, await StatusAsync(t, first.Id));
        Assert.Equal(PendingStatus.Pending, await StatusAsync(t, second.Id));
    }

    [Fact]
    public async Task An_item_edit_does_not_supersede_a_pending_note_link_or_attachment()
    {
        var eve = FakeUser.Editor("Eve");
        var bob = FakeUser.Editor("Bob");
        using var t = new TestDb(eve);
        var sol = await SeedSolutionAsync(t);
        var approvals = new TestServices(t.Db, eve).Approvals;
        var note = await approvals.SubmitAsync("Comment", "Create", "Solution", sol.Id, "Live", new { Body = "a note" });
        var link = await approvals.SubmitAsync("Link", "Create", "Solution", sol.Id, "Live", new { ToId = 7 });
        var file = await approvals.SubmitAsync("Attachment", "Create", "Solution", sol.Id, "a.txt", new { FileName = "a.txt" });

        await new TestServices(t.Db, bob).Content.UpdateAsync("Solution", sol, s => s.Title = "Rewritten", null);

        Assert.Equal(PendingStatus.Pending, await StatusAsync(t, note.Id));
        Assert.Equal(PendingStatus.Pending, await StatusAsync(t, link.Id));
        Assert.Equal(PendingStatus.Pending, await StatusAsync(t, file.Id));
        Assert.Equal(4, await t.Db.PendingChanges.CountAsync(c => c.Status == PendingStatus.Pending));
    }

    [Fact]
    public async Task A_note_does_not_supersede_a_pending_item_edit()
    {
        var eve = FakeUser.Editor("Eve");
        using var t = new TestDb(eve);
        var sol = await SeedSolutionAsync(t);
        var services = new TestServices(t.Db, eve);
        await services.Content.UpdateAsync("Solution", sol, s => s.Title = "Rewritten", null);
        var edit = await t.Db.PendingChanges.SingleAsync();

        await services.Approvals.SubmitAsync("Comment", "Create", "Solution", sol.Id, "Live", new { Body = "a note" });

        Assert.Equal(PendingStatus.Pending, await StatusAsync(t, edit.Id));
    }

    [Fact]
    public async Task An_item_delete_supersedes_an_older_item_edit()
    {
        var eve = FakeUser.Editor("Eve");
        using var t = new TestDb(eve);
        var sol = await SeedSolutionAsync(t);
        var services = new TestServices(t.Db, eve);
        await services.Content.UpdateAsync("Solution", sol, s => s.Title = "Rewritten", null);
        var edit = await t.Db.PendingChanges.SingleAsync();

        await services.Content.DeleteAsync("Solution", sol);

        Assert.Equal(PendingStatus.Superseded, await StatusAsync(t, edit.Id));
        Assert.Equal("Delete", (await t.Db.PendingChanges.SingleAsync(c => c.Status == PendingStatus.Pending)).Action);
    }
}
