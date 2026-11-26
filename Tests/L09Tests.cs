using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>L09: the author's bell never links to /Approvals, which they cannot open.</summary>
public class L09Tests
{
    [Fact]
    public async Task Rejected_new_item_links_the_author_to_the_list_page()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        await new TestServices(t.Db, editor).Content.CreateAsync("Solution", new Solution { Title = "Proposed", Category = "Net" }, null);
        var changeId = (await t.Db.PendingChanges.SingleAsync()).Id;

        using var adminDb = t.As(admin);
        await new TestServices(adminDb, admin).Approvals.RejectAsync(changeId, "No");

        var note = await t.As(admin).Notifications.SingleAsync(n => n.Username == "eve");
        Assert.Equal("/Solutions", note.Url);
    }

    [Fact]
    public async Task Approved_deletion_links_the_author_to_the_list_page()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = new Solution { Title = "Live", Category = "Net", Summary = "s" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        await new TestServices(t.Db, editor).Content.DeleteAsync("Solution", sol);
        var changeId = (await t.Db.PendingChanges.SingleAsync()).Id;

        using var adminDb = t.As(admin);
        await new TestServices(adminDb, admin).Approvals.ApproveAsync(changeId);

        var note = await t.As(admin).Notifications.SingleAsync(n => n.Username == "eve");
        Assert.Equal("/Solutions", note.Url);
    }
}
