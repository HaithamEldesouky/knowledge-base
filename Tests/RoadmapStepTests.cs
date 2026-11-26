using System.Text;
using ITKnowledgeBase.Data;
using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages.GetStarted;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;

namespace Tests;

/// <summary>Newcomer steps are managed by admins and mentors and edited directly: step
/// attachments skip approval, and a plain Write user can manage neither steps nor their files.</summary>
public class RoadmapStepTests
{
    private static FakeUser Mentor(string name) => new()
    {
        Name = name, Username = name.ToLowerInvariant(), CanWrite = false, CanDelete = false, IsMentor = true
    };

    private static async Task<RoadmapItem> SeedStepAsync(TestDb t)
    {
        var step = new RoadmapItem { Title = "Set up VPN", SortOrder = 10 };
        t.Db.RoadmapItems.Add(step);
        await t.Db.SaveChangesAsync();
        return step;
    }

    /// <summary>Posts one small text file to the /api/attachments handler as <paramref name="user"/>.</summary>
    private static async Task<int?> UploadAsync(TestDb t, IUserContext user, string ownerType, int ownerId)
    {
        var bytes = Encoding.UTF8.GetBytes("step notes");
        var file = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "notes.txt")
        {
            Headers = new HeaderDictionary(), ContentType = "text/plain"
        };
        var http = new DefaultHttpContext();
        http.Request.ContentType = "multipart/form-data; boundary=x";
        http.Request.Form = new FormCollection(new Dictionary<string, StringValues>
        {
            ["ownerType"] = ownerType, ["ownerId"] = ownerId.ToString()
        }, new FormFileCollection { file });

        var services = new TestServices(t.Db, user);
        var storage = new FileStorageService(new TempEnv(), NullLogger<FileStorageService>.Instance);
        var activity = new ActivityService(t.Db, user, NullLogger<ActivityService>.Instance);
        var result = await ApiEndpoints.UploadAttachmentAsync(http.Request, t.Db, storage,
            new AttachmentTextExtractor(NullLogger<AttachmentTextExtractor>.Instance), user, services.Approvals, activity, default);
        return (result as IStatusCodeHttpResult)?.StatusCode;
    }

    [Fact]
    public async Task Upload_by_mentor_to_a_step_is_applied_without_approval()
    {
        var mentor = Mentor("Milo");
        using var t = new TestDb(mentor);
        var step = await SeedStepAsync(t);

        var status = await UploadAsync(t, mentor, RoadmapService.OwnerType, step.Id);

        Assert.Equal(200, status);
        var att = await t.Db.Attachments.SingleAsync();
        Assert.Equal(RoadmapService.OwnerType, att.OwnerType);
        Assert.Equal(step.Id, att.OwnerId);
        Assert.False(await t.Db.PendingChanges.AnyAsync());
    }

    [Fact]
    public async Task Upload_by_plain_writer_to_a_step_is_forbidden()
    {
        var editor = FakeUser.Editor("Eve");
        using var t = new TestDb(editor);
        var step = await SeedStepAsync(t);

        var status = await UploadAsync(t, editor, RoadmapService.OwnerType, step.Id);

        Assert.Equal(403, status);
        Assert.False(await t.Db.Attachments.AnyAsync());
        Assert.False(await t.Db.PendingChanges.AnyAsync());
    }

    [Fact]
    public async Task Upload_by_non_admin_to_a_content_item_still_waits_for_approval()
    {
        var editor = FakeUser.Editor("Eve");
        using var t = new TestDb(editor);
        var sol = new Solution { Title = "Live", Category = "Net" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();

        var status = await UploadAsync(t, editor, "Solution", sol.Id);

        Assert.Equal(200, status);
        Assert.False(await t.Db.Attachments.AnyAsync());
        Assert.Equal("Attachment", (await t.Db.PendingChanges.SingleAsync()).ChangeType);
    }

    private static ManageModel NewManage(TestDb t, IUserContext user)
    {
        var kit = new TestRoadmap(t.Db, user);
        return new(kit.Roadmap, user, new ActivityService(t.Db, user, NullLogger<ActivityService>.Instance),
            new HtmlSanitizerService(), kit.Mentors, TestVideo.Service());
    }

    [Fact]
    public async Task Manage_rejects_a_user_who_is_neither_admin_nor_mentor()
    {
        var editor = FakeUser.Editor("Eve");
        using var t = new TestDb(editor);

        var result = await NewManage(t, editor).OnGetAsync(null);

        Assert.Equal("/AccessDenied", Assert.IsType<RedirectToPageResult>(result).PageName);
    }

    [Fact]
    public async Task Delete_step_removes_its_attachments()
    {
        var admin = FakeUser.Admin("Ann");
        using var t = new TestDb(admin);
        var step = await SeedStepAsync(t);
        await UploadAsync(t, admin, RoadmapService.OwnerType, step.Id);

        await Roadmap(t.Db).DeleteAsync(step.Id);

        Assert.False(await t.Db.Attachments.AnyAsync());
    }

    [Fact]
    public async Task Manage_opens_for_a_mentor()
    {
        var mentor = Mentor("Milo");
        using var t = new TestDb(mentor);

        var result = await NewManage(t, mentor).OnGetAsync(null);

        Assert.IsType<PageResult>(result);
    }

    private static RoadmapService Roadmap(AppDbContext db) =>
        new TestRoadmap(db, FakeUser.Admin("Admin")).Roadmap;
}
