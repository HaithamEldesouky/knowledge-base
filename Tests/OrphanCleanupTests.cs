using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Tests;

/// <summary>#183: a v1 API delete takes what hangs off the item with it, and approving a file
/// for an item deleted since leaves no orphan attachment row.</summary>
public class OrphanCleanupTests
{
    [Fact]
    public async Task V1_delete_removes_links_attachments_notes_favourites_and_list_entries()
    {
        var admin = FakeUser.Admin("Boss");
        using var t = new TestDb(admin);
        var gone = new Solution { Title = "Gone", Category = "C" };
        var other = new Solution { Title = "Other", Category = "C" };
        var list = new UserList { Username = "boss", Name = "Mine" };
        t.Db.AddRange(gone, other, list);
        await t.Db.SaveChangesAsync();
        t.Db.Links.Add(new ItemLink { FromType = "Solution", FromId = other.Id, ToType = "Solution", ToId = gone.Id });
        t.Db.Attachments.Add(new Attachment { OwnerType = "Solution", OwnerId = gone.Id, FileName = "a.txt", Url = "/media/a.txt" });
        t.Db.Comments.Add(new Comment { ItemType = "Solution", ItemId = gone.Id, Author = "Boss", Body = "note" });
        t.Db.Favorites.Add(new Favorite { Username = "boss", ItemType = "Solution", ItemId = gone.Id });
        t.Db.UserListItems.Add(new UserListItem { ListId = list.Id, ItemType = "Solution", ItemId = gone.Id });
        await t.Db.SaveChangesAsync();
        var svc = new TestServices(t.Db, admin);
        var http = new DefaultHttpContext
        {
            // DeleteItemAsync resolves ApprovalService off the request to close what was queued.
            RequestServices = new ServiceCollection().AddSingleton(svc.Approvals).BuildServiceProvider(),
        };
        http.Items["ApiWrite"] = true;

        var result = await ApiV1Endpoints.DeleteItemAsync("Solution", gone, svc.Content, http);

        Assert.Equal(204, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        Assert.False(await t.Db.Solutions.IgnoreQueryFilters().AnyAsync(s => s.Id == gone.Id));
        Assert.False(await t.Db.Links.AnyAsync());
        Assert.False(await t.Db.Attachments.AnyAsync());
        Assert.False(await t.Db.Comments.AnyAsync());
        Assert.False(await t.Db.Favorites.AnyAsync());
        Assert.False(await t.Db.UserListItems.AnyAsync());
    }

    [Fact]
    public async Task Approving_an_attachment_for_a_deleted_item_fails_and_adds_no_row()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = new Solution { Title = "Live", Category = "C" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        await new TestServices(t.Db, editor).Approvals.SubmitAsync("Attachment", "Create", "Solution", sol.Id, "notes.txt",
            new { FileName = "notes.txt", Url = "/media/x.txt", SizeBytes = 12L, ContentType = "text/plain" });
        t.Db.Solutions.Remove(sol);
        await t.Db.SaveChangesAsync();
        using var adminDb = t.As(admin);
        var approvals = new TestServices(adminDb, admin).Approvals;
        var change = Assert.Single(await approvals.PendingAsync());

        var (ok, error) = await approvals.ApproveAsync(change.Id);

        Assert.False(ok);
        Assert.Equal("The item this change belongs to no longer exists.", error);
        Assert.False(await adminDb.Attachments.AnyAsync());
    }
}
