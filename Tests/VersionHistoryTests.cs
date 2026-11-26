using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages.History;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

// The versions of a content item: what each one changed, who wrote it, and who may delete one.
public class VersionHistoryTests
{
    [Fact]
    public void ChangedFields_names_only_the_fields_that_differ()
    {
        var older = new Solution { Title = "Old", Category = "Net", ContentHtml = "<p>a</p>", Tags = "x" };
        var newer = new Solution { Title = "New", Category = "Net", ContentHtml = "<p>b</p>", Tags = "x" };
        using var t = new TestDb(FakeUser.Admin("seed"));
        var rev = new RevisionService(t.Db);

        var changed = RevisionService.ChangedFields("Solution", rev.Serialize("Solution", older), rev.Serialize("Solution", newer));

        Assert.Equal(new[] { "Title", "Content" }, changed);
    }

    [Fact]
    public void ChangedFields_labels_fields_as_a_reader_says_them()
    {
        var older = new Project { Name = "P", HowToUseHtml = "a", OwnerUsername = "amy" };
        var newer = new Project { Name = "P", HowToUseHtml = "b", OwnerUsername = "bob" };
        using var t = new TestDb(FakeUser.Admin("seed"));
        var rev = new RevisionService(t.Db);

        var changed = RevisionService.ChangedFields("Project", rev.Serialize("Project", older), rev.Serialize("Project", newer));

        Assert.Equal(new[] { "Owner", "How to use" }, changed);
    }

    [Fact]
    public async Task Versions_credit_each_state_to_its_author_and_name_what_changed()
    {
        var alice = FakeUser.Admin("Alice");
        var bob = FakeUser.Admin("Bob");
        using var t = new TestDb(alice);
        var sol = new Solution { Title = "First", Category = "Net" };
        await new TestServices(t.Db, alice).Content.CreateAsync("Solution", sol, null);
        await new TestServices(t.Db, bob).Content.UpdateAsync("Solution", sol, s => s.Title = "Second", null);

        var versions = await new RevisionService(t.Db).VersionsAsync("Solution", sol);

        Assert.Collection(versions,
            current =>
            {
                Assert.True(current.IsCurrent);
                Assert.Equal(2, current.Number);
                Assert.Equal("Bob", current.SavedBy);
                Assert.Equal(new[] { "Title" }, current.Changed);
            },
            oldest =>
            {
                Assert.Equal(1, oldest.Number);
                Assert.Equal("Alice", oldest.SavedBy);
                Assert.Empty(oldest.Changed);
            });
    }

    [Fact]
    public async Task DeleteVersion_by_non_admin_is_denied_and_keeps_the_version()
    {
        var editor = FakeUser.Editor("Eve");
        using var t = new TestDb(editor);
        var revision = await SeedRevisionAsync(t);

        var result = await HistoryPage(t, editor).OnPostDeleteAsync("Solution", revision.EntityId, revision.Id);

        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal("/AccessDenied", redirect.PageName);
        Assert.True(await t.Db.Revisions.AnyAsync(r => r.Id == revision.Id));
        Assert.Empty(await t.Db.PendingChanges.ToListAsync());
    }

    [Fact]
    public async Task DeleteVersion_by_admin_removes_it_directly_and_logs()
    {
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(admin);
        var revision = await SeedRevisionAsync(t);

        await HistoryPage(t, admin).OnPostDeleteAsync("Solution", revision.EntityId, revision.Id);

        Assert.False(await t.Db.Revisions.AnyAsync(r => r.Id == revision.Id));
        Assert.Empty(await t.Db.PendingChanges.ToListAsync());
        Assert.True(await t.Db.ActivityLogs.AnyAsync(a => a.Action == "Deleted" && a.EntityType == "Revision" && a.EntityId == revision.Id));
    }

    [Fact]
    public async Task Restore_rejects_a_revision_of_another_item()
    {
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(admin);
        var revision = await SeedRevisionAsync(t);
        var other = new Solution { Title = "Other", Category = "Net" };
        t.Db.Solutions.Add(other);
        await t.Db.SaveChangesAsync();

        var result = await HistoryPage(t, admin).OnPostRestoreAsync("Solution", other.Id, revision.Id);

        Assert.IsType<NotFoundResult>(result);
        Assert.Equal("Other", (await t.As(admin).Solutions.SingleAsync(s => s.Id == other.Id)).Title);
    }

    private static async Task<Revision> SeedRevisionAsync(TestDb t)
    {
        var sol = new Solution { Title = "Live", Category = "Net" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        new RevisionService(t.Db).Capture("Solution", sol.Id, sol, "Someone");
        await t.Db.SaveChangesAsync();
        return await t.Db.Revisions.SingleAsync();
    }

    private static IndexModel HistoryPage(TestDb t, FakeUser user)
    {
        var services = new TestServices(t.Db, user);
        var activity = new ActivityService(t.Db, user, NullLogger<ActivityService>.Instance);
        return new IndexModel(t.Db, new RevisionService(t.Db), user, services.Content, activity, TestVideo.Service())
        {
            TempData = new TempDataDictionary(new DefaultHttpContext(), new NoTempDataStore())
        };
    }

    private sealed class NoTempDataStore : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    [Fact]
    public void A_project_versions_its_featured_video_and_captions()
    {
        var older = new Project { Name = "P", VideoUrl = "/media/a.mp4", VideoCaptionsUrl = "/media/a.vtt", VideoTranscript = "one" };
        var newer = new Project { Name = "P", VideoUrl = "/media/b.mp4", VideoCaptionsUrl = "/media/b.vtt", VideoTranscript = "two" };
        using var t = new TestDb(FakeUser.Admin("seed"));
        var rev = new RevisionService(t.Db);

        var changed = RevisionService.ChangedFields("Project", rev.Serialize("Project", older), rev.Serialize("Project", newer));
        var restored = new Project { Name = "P" };
        rev.Apply("Project", restored, rev.Serialize("Project", older));

        Assert.Equal(new[] { "Video", "Video captions" }, changed);
        Assert.Equal("/media/a.mp4", restored.VideoUrl);
        Assert.Equal("/media/a.vtt", restored.VideoCaptionsUrl);
    }
}
