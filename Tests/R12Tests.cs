using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>R12: notes, links and attachments left pending on a deleted item close themselves
/// instead of waiting in the queue for a hand-written rejection.</summary>
public class R12Tests
{
    [Fact]
    public async Task Delete_closes_pending_child_changes_and_tells_their_authors()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = new Solution { Title = "Live", Category = "Net", Summary = "s" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        var mine = new TestServices(t.Db, editor).Approvals;
        await mine.SubmitAsync("Comment", "Create", "Solution", sol.Id, sol.Title, new { Body = "a note" });
        await mine.SubmitAsync("Attachment", "Create", "Solution", sol.Id, sol.Title,
            new { FileName = "notes.txt", Url = "/media/notes.txt" });

        using var adminDb = t.As(admin);
        var live = await adminDb.Solutions.SingleAsync(s => s.Id == sol.Id);
        await new TestServices(adminDb, admin).Content.DeleteAsync("Solution", live);

        using var read = t.As(admin);
        var closed = await read.PendingChanges.ToListAsync();
        Assert.Equal(2, closed.Count);
        Assert.All(closed, c => Assert.Equal(PendingStatus.Rejected, c.Status));
        Assert.All(closed, c => Assert.Equal(ApprovalService.DeletedReason, c.Reason));
        Assert.All(closed, c => Assert.Equal("Root", c.ReviewedBy));
        Assert.Equal(2, await read.Notifications.CountAsync(n => n.Username == "eve"));
    }

    [Fact]
    public async Task Delete_links_the_authors_bell_to_the_list_page_not_the_deleted_item()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = new Solution { Title = "Live", Category = "Net", Summary = "s" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        await new TestServices(t.Db, editor).Approvals
            .SubmitAsync("Comment", "Create", "Solution", sol.Id, sol.Title, new { Body = "a note" });

        using var adminDb = t.As(admin);
        var live = await adminDb.Solutions.SingleAsync(s => s.Id == sol.Id);
        await new TestServices(adminDb, admin).Content.DeleteAsync("Solution", live);

        using var read = t.As(admin);
        var bell = await read.Notifications.SingleAsync(n => n.Username == "eve");
        Assert.Equal("/Solutions", bell.Url);
    }

    [Fact]
    public async Task Delete_leaves_another_items_pending_changes_alone()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var doomed = new Solution { Title = "Doomed", Category = "Net", Summary = "s" };
        var kept = new Solution { Title = "Kept", Category = "Net", Summary = "s" };
        t.Db.Solutions.AddRange(doomed, kept);
        await t.Db.SaveChangesAsync();
        var mine = new TestServices(t.Db, editor).Approvals;
        await mine.SubmitAsync("Comment", "Create", "Solution", doomed.Id, doomed.Title, new { Body = "goes" });
        await mine.SubmitAsync("Comment", "Create", "Solution", kept.Id, kept.Title, new { Body = "stays" });

        using var adminDb = t.As(admin);
        var live = await adminDb.Solutions.SingleAsync(s => s.Id == doomed.Id);
        await new TestServices(adminDb, admin).Content.DeleteAsync("Solution", live);

        using var read = t.As(admin);
        var still = await read.PendingChanges.SingleAsync(c => c.Status == PendingStatus.Pending);
        Assert.Equal(kept.Id, still.TargetId);
    }
}
