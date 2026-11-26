using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>M06: approving a non-admin's change keeps the Published value they submitted, so a
/// draft stays a draft and an unpublish takes effect, instead of approval forcing it live.</summary>
public class M06Tests
{
    [Fact]
    public async Task Approving_an_unpublish_keeps_the_item_a_draft()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        var reader = FakeUser.Viewer("Reader");
        using var t = new TestDb(editor);
        var sol = new Solution { Title = "Live", Category = "Net", Summary = "as published" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        await new TestServices(t.Db, editor).Content
            .UpdateAsync("Solution", sol, s => { s.Title = "Draft rewrite"; s.IsPublished = false; }, null);
        var changeId = (await t.Db.PendingChanges.SingleAsync()).Id;

        using var adminDb = t.As(admin);
        var (ok, error) = await new TestServices(adminDb, admin).Approvals.ApproveAsync(changeId);

        Assert.True(ok, error);
        var saved = await t.As(admin).Solutions.SingleAsync(s => s.Id == sol.Id);
        Assert.Equal("Draft rewrite", saved.Title);
        Assert.False(saved.IsPublished);
        Assert.False(await t.As(reader).Solutions.AnyAsync(s => s.Id == sol.Id));
        Assert.True(await t.As(editor).Solutions.AnyAsync(s => s.Id == sol.Id));
    }

    [Fact]
    public async Task Approving_a_published_create_publishes_it()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        var reader = FakeUser.Viewer("Reader");
        using var t = new TestDb(editor);
        await new TestServices(t.Db, editor).Content
            .CreateAsync("Solution", new Solution { Title = "Proposed", Category = "Net", IsPublished = true }, null);
        var changeId = (await t.Db.PendingChanges.SingleAsync()).Id;

        using var adminDb = t.As(admin);
        var (ok, error) = await new TestServices(adminDb, admin).Approvals.ApproveAsync(changeId);

        Assert.True(ok, error);
        Assert.True((await t.As(reader).Solutions.SingleAsync(s => s.Title == "Proposed")).IsPublished);
    }
}
