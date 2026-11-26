using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>S04: approving a link change names which end is missing — the card's own item
/// ("The item this change belongs to no longer exists.") or the link's other end
/// ("The linked item no longer exists."), instead of always blaming the card's item.</summary>
public class S04Tests
{
    [Fact]
    public async Task Approving_a_link_whose_other_end_is_gone_names_the_linked_item()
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
        Assert.Equal("The linked item no longer exists.", error);
        Assert.False(await t.As(admin).Links.AnyAsync());
    }

    [Fact]
    public async Task Approving_a_link_whose_own_item_is_gone_names_the_card_item()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var from = await SeedAsync(t, "Gone");
        var to = await SeedAsync(t, "Stays");
        var change = await new TestServices(t.Db, editor).Approvals.SubmitAsync("Link", "Create", "Solution", from.Id, from.Title,
            new { FromType = "Solution", FromId = from.Id, ToType = "Solution", ToId = to.Id });
        using var adminDb = t.As(admin);
        adminDb.Solutions.Remove(await adminDb.Solutions.SingleAsync(s => s.Id == from.Id));
        await adminDb.SaveChangesAsync();

        var (ok, error) = await new TestServices(adminDb, admin).Approvals.ApproveAsync(change.Id);

        Assert.False(ok);
        Assert.Equal("The item this change belongs to no longer exists.", error);
        Assert.False(await t.As(admin).Links.AnyAsync());
    }

    private static async Task<Solution> SeedAsync(TestDb t, string title)
    {
        var sol = new Solution { Title = title, Category = "Net", Summary = "s" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        return sol;
    }
}
