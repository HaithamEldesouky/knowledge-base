using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>L10: approving a note or a link whose item was deleted meanwhile is refused with
/// "no longer exists", like a content change, instead of storing an orphan row.</summary>
public class L10Tests
{
    [Fact]
    public async Task Approving_a_note_on_a_deleted_item_is_refused()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = await SeedAsync(t, "Gone");
        var change = await new TestServices(t.Db, editor).Approvals
            .SubmitAsync("Comment", "Create", "Solution", sol.Id, sol.Title, new { Body = "a note" });
        using var adminDb = t.As(admin);
        adminDb.Solutions.Remove(await adminDb.Solutions.SingleAsync(s => s.Id == sol.Id));
        await adminDb.SaveChangesAsync();

        var (ok, error) = await new TestServices(adminDb, admin).Approvals.ApproveAsync(change.Id);

        Assert.False(ok);
        Assert.Contains("no longer exists", error);
        Assert.False(await t.As(admin).Comments.AnyAsync());
        Assert.Equal(PendingStatus.Pending, (await t.As(admin).PendingChanges.SingleAsync(c => c.Id == change.Id)).Status);
    }

    [Fact]
    public async Task Approving_a_link_to_a_deleted_item_is_refused()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var from = await SeedAsync(t, "Stays");
        var to = await SeedAsync(t, "Gone");
        var change = await new TestServices(t.Db, editor).Approvals.SubmitAsync("Link", "Create", "Solution", from.Id, from.Title,
            new { FromType = "Solution", FromId = from.Id, ToType = "Solution", ToId = to.Id });
        using var adminDb = t.As(admin);
        adminDb.Solutions.Remove(await adminDb.Solutions.SingleAsync(s => s.Id == to.Id));
        await adminDb.SaveChangesAsync();

        var (ok, error) = await new TestServices(adminDb, admin).Approvals.ApproveAsync(change.Id);

        Assert.False(ok);
        Assert.Contains("no longer exists", error);
        Assert.False(await t.As(admin).Links.AnyAsync());
    }

    [Fact]
    public async Task AddAsync_refuses_a_link_to_a_missing_item()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        var sol = await SeedAsync(t, "Stays");

        var added = await new LinkService(t.Db).AddAsync("Solution", sol.Id, "Script", 999, "tester");

        Assert.False(added);
        Assert.False(await t.Db.Links.AnyAsync());
    }

    private static async Task<Solution> SeedAsync(TestDb t, string title)
    {
        var sol = new Solution { Title = title, Category = "Net", Summary = "s" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        return sol;
    }
}
