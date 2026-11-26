using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

// M11: an attachment download goes through the parent's draft visibility, so a draft's files
// are served to its last editor and admins only; anyone else gets a 404.
public class M11Tests
{
    [Fact]
    public async Task Download_of_a_drafts_attachment_is_404_for_others_and_served_to_its_editor()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        var draft = new Solution { Title = "Draft", Category = "X", IsPublished = false, UpdatedBy = "Alice" };
        t.Db.Solutions.Add(draft);
        await t.Db.SaveChangesAsync();
        var storage = new FileStorageService(new TempEnv(), NullLogger<FileStorageService>.Instance);
        var url = FileStorageService.MediaPrefix + $"{Guid.NewGuid():N}.txt";
        await File.WriteAllTextAsync(storage.LocalPath(url), "x");
        var att = new Attachment { OwnerType = "Solution", OwnerId = draft.Id, FileName = "a.txt", Url = url };
        t.Db.Attachments.Add(att);
        await t.Db.SaveChangesAsync();

        using var bobDb = t.As(FakeUser.Viewer("Bob"));
        var asBob = await ApiEndpoints.DownloadAttachmentAsync(att.Id, bobDb, storage, FakeUser.Viewer("Bob"), CancellationToken.None);
        using var aliceDb = t.As(FakeUser.Editor("Alice"));
        var asAlice = await ApiEndpoints.DownloadAttachmentAsync(att.Id, aliceDb, storage, FakeUser.Editor("Alice"), CancellationToken.None);

        Assert.IsType<NotFound>(asBob);
        Assert.IsType<PhysicalFileHttpResult>(asAlice);
        File.Delete(storage.LocalPath(url));
    }
}
