using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>S03: deleting an item also closes a pending link change filed on another card that
/// still points at it, not just changes filed directly on the deleted item's own card.</summary>
public class S03Tests
{
    [Fact]
    public async Task Delete_closes_a_pending_link_filed_on_another_card_that_points_to_it()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var proj = new Project { Name = "Doomed project", Summary = "s", HowToUseHtml = "<p>x</p>", OwnerUsername = "N/A" };
        var sol = new Solution { Title = "Kept solution", Category = "Net", Summary = "s" };
        t.Db.Projects.Add(proj);
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();

        // The link change is filed on the Solution's card (the end the editor doesn't decide),
        // but its payload points at the Project that is about to be deleted.
        await new TestServices(t.Db, editor).Approvals.SubmitAsync("Link", "Create", "Solution", sol.Id, sol.Title,
            new { FromType = "Project", FromId = proj.Id, ToType = "Solution", ToId = sol.Id });

        using var adminDb = t.As(admin);
        var live = await adminDb.Projects.SingleAsync(p => p.Id == proj.Id);
        await new TestServices(adminDb, admin).Content.DeleteAsync("Project", live);

        using var read = t.As(admin);
        var change = await read.PendingChanges.SingleAsync();
        Assert.Equal(PendingStatus.Rejected, change.Status);
        // Filed on the kept Solution, so the reason names the end that went, not that card (#328).
        Assert.Equal("the linked item “Doomed project” was deleted", change.Reason);
        Assert.Equal("Root", change.ReviewedBy);
        Assert.Equal(1, await read.Notifications.CountAsync(n => n.Username == "eve"));
    }

    [Fact]
    public async Task Delete_leaves_a_pending_link_on_another_card_alone_when_it_does_not_point_at_it()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var doomed = new Project { Name = "Doomed project", Summary = "s", HowToUseHtml = "<p>x</p>", OwnerUsername = "N/A" };
        var untouched = new Project { Name = "Untouched project", Summary = "s", HowToUseHtml = "<p>x</p>", OwnerUsername = "N/A" };
        var sol = new Solution { Title = "Kept solution", Category = "Net", Summary = "s" };
        t.Db.Projects.AddRange(doomed, untouched);
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();

        await new TestServices(t.Db, editor).Approvals.SubmitAsync("Link", "Create", "Solution", sol.Id, sol.Title,
            new { FromType = "Project", FromId = untouched.Id, ToType = "Solution", ToId = sol.Id });

        using var adminDb = t.As(admin);
        var live = await adminDb.Projects.SingleAsync(p => p.Id == doomed.Id);
        await new TestServices(adminDb, admin).Content.DeleteAsync("Project", live);

        using var read = t.As(admin);
        var still = await read.PendingChanges.SingleAsync();
        Assert.Equal(PendingStatus.Pending, still.Status);
    }
}
