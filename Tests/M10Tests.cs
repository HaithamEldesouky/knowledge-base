using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

// M10: deleting an item must take its links, attachments (and their files), notes, favourites
// and list entries with it, and leave other items' rows alone.
public class M10Tests
{
    [Fact]
    public async Task Delete_removes_links_attachments_notes_favourites_and_list_entries()
    {
        var user = FakeUser.Admin("Alice");
        using var t = new TestDb(user);
        var gone = new Solution { Title = "Gone", Category = "Net" };
        var kept = new Solution { Title = "Kept", Category = "Net" };
        t.Db.Solutions.AddRange(gone, kept);
        await t.Db.SaveChangesAsync();

        var services = new TestServices(t.Db, user);
        var storage = services.Storage;
        var goneUrl = FileStorageService.MediaPrefix + $"{Guid.NewGuid():N}.txt";
        var keptUrl = FileStorageService.MediaPrefix + $"{Guid.NewGuid():N}.txt";
        await File.WriteAllTextAsync(storage.LocalPath(goneUrl), "x");
        await File.WriteAllTextAsync(storage.LocalPath(keptUrl), "x");

        var list = new UserList { Username = "alice", Name = "Mine" };
        t.Db.UserLists.Add(list);
        await t.Db.SaveChangesAsync();
        foreach (var s in new[] { gone, kept })
        {
            t.Db.Attachments.Add(new Attachment { OwnerType = "Solution", OwnerId = s.Id, FileName = "a.txt", Url = s == gone ? goneUrl : keptUrl });
            t.Db.Comments.Add(new Comment { ItemType = "Solution", ItemId = s.Id, Author = "Alice", Body = "note" });
            t.Db.Favorites.Add(new Favorite { Username = "alice", ItemType = "Solution", ItemId = s.Id });
            t.Db.UserListItems.Add(new UserListItem { ListId = list.Id, ItemType = "Solution", ItemId = s.Id });
        }
        t.Db.Links.Add(new ItemLink { FromType = "Solution", FromId = kept.Id, ToType = "Solution", ToId = gone.Id });
        await t.Db.SaveChangesAsync();
        var id = gone.Id;

        await services.Content.DeleteAsync("Solution", gone);

        Assert.False(await t.Db.Attachments.AnyAsync(a => a.OwnerType == "Solution" && a.OwnerId == id));
        Assert.False(await t.Db.Comments.AnyAsync(c => c.ItemType == "Solution" && c.ItemId == id));
        Assert.False(await t.Db.Favorites.AnyAsync(f => f.ItemType == "Solution" && f.ItemId == id));
        Assert.False(await t.Db.UserListItems.AnyAsync(li => li.ItemType == "Solution" && li.ItemId == id));
        Assert.False(await t.Db.Links.AnyAsync());
        Assert.False(File.Exists(storage.LocalPath(goneUrl)));

        Assert.True(await t.Db.Attachments.AnyAsync(a => a.OwnerId == kept.Id));
        Assert.True(await t.Db.Comments.AnyAsync(c => c.ItemId == kept.Id));
        Assert.True(await t.Db.Favorites.AnyAsync(f => f.ItemId == kept.Id));
        Assert.True(await t.Db.UserListItems.AnyAsync(li => li.ItemId == kept.Id));
        Assert.True(File.Exists(storage.LocalPath(keptUrl)));
        File.Delete(storage.LocalPath(keptUrl));
    }
}
