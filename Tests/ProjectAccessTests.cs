using System.Text;
using ITKnowledgeBase.Data;
using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;

namespace Tests;

public class ProjectAccessTests
{
    private static Project Owned(string owner, params string[] editors) => new()
    {
        OwnerUsername = owner,
        Editors = editors.Select(u => new ProjectEditor { Username = u }).ToList()
    };

    [Fact]
    public void Owner_can_edit_and_manage()
    {
        var p = Owned("alice", "bob");
        Assert.True(ProjectAccess.CanEdit(p, FakeUser.Editor("alice")));
        Assert.True(ProjectAccess.CanManage(p, FakeUser.Editor("alice")));
    }

    [Fact]
    public void Listed_editor_can_edit_but_not_manage()
    {
        var p = Owned("alice", "bob");
        var bob = FakeUser.Editor("bob");
        Assert.True(ProjectAccess.CanEdit(p, bob));
        Assert.False(ProjectAccess.CanManage(p, bob));
    }

    [Fact]
    public void Other_editor_cannot_edit_owned_project()
    {
        var p = Owned("alice", "bob");
        Assert.False(ProjectAccess.CanEdit(p, FakeUser.Editor("carol")));
        Assert.False(ProjectAccess.CanManage(p, FakeUser.Editor("carol")));
    }

    [Fact]
    public void Admin_can_edit_and_manage_any_project()
    {
        var p = Owned("alice", "bob");
        var admin = FakeUser.Admin("dan");
        Assert.True(ProjectAccess.CanEdit(p, admin));
        Assert.True(ProjectAccess.CanManage(p, admin));
    }

    [Fact]
    public void Viewer_cannot_edit()
    {
        var p = Owned("alice");
        Assert.False(ProjectAccess.CanEdit(p, FakeUser.Viewer("eve")));
    }

    [Fact]
    public void Legacy_project_without_owner_is_editable_by_any_editor()
    {
        var p = new Project { OwnerUsername = null };
        Assert.True(ProjectAccess.CanEdit(p, FakeUser.Editor("carol")));
        Assert.True(ProjectAccess.CanManage(p, FakeUser.Editor("carol"))); // may claim ownership
        Assert.False(ProjectAccess.CanEdit(p, FakeUser.Viewer("eve")));
    }

    [Fact]
    public void Project_with_NA_owner_is_editable_by_any_editor_like_an_unowned_one()
    {
        var p = new Project { OwnerUsername = OwnerRef.NA };
        Assert.True(ProjectAccess.CanEdit(p, FakeUser.Editor("carol")));
        Assert.True(ProjectAccess.CanManage(p, FakeUser.Editor("carol"))); // may set a real owner
        Assert.False(ProjectAccess.CanEdit(p, FakeUser.Viewer("eve")));
    }

    [Fact]
    public void Owner_match_is_case_insensitive()
    {
        var p = Owned("Alice");
        Assert.True(ProjectAccess.CanEdit(p, new FakeUser { Username = "alice", CanWrite = true }));
    }

    // #348: a project's files and cross-links follow its access list, as its Edit page does.

    private static readonly FakeUser Alice = FakeUser.Editor("alice"); // owner
    private static readonly FakeUser Bob = FakeUser.Editor("bob");     // listed editor
    private static readonly FakeUser Carol = FakeUser.Editor("carol"); // writer, not on the list
    private static readonly FakeUser Root = FakeUser.Admin("root");

    [Fact]
    public async Task Upload_to_a_project_by_a_non_editor_is_refused_and_queues_nothing()
    {
        using var t = new TestDb(Root);
        var p = await SeedProjectAsync(t, "alice", "bob");

        Assert.Equal(403, await UploadAsync(t, Carol, "Project", p.Id));

        Assert.Empty(await t.Db.PendingChanges.ToListAsync());
        Assert.Empty(await t.Db.Attachments.ToListAsync());
    }

    [Fact]
    public async Task Upload_to_a_draft_project_by_a_non_editor_is_refused_not_missing()
    {
        using var t = new TestDb(Root);
        var p = await SeedProjectAsync(t, "alice", "bob");
        p.IsPublished = false;
        p.UpdatedBy = "alice";
        await t.Db.SaveChangesAsync();

        Assert.Equal(403, await UploadAsync(t, Carol, "Project", p.Id));
    }

    [Fact]
    public async Task Upload_to_a_project_by_owner_or_listed_editor_goes_to_approval()
    {
        using var t = new TestDb(Root);
        var p = await SeedProjectAsync(t, "alice", "bob");

        Assert.Equal(200, await UploadAsync(t, Bob, "Project", p.Id));
        Assert.Equal(200, await UploadAsync(t, Alice, "Project", p.Id));

        Assert.NotEmpty(await t.Db.PendingChanges.ToListAsync());
        Assert.Empty(await t.Db.Attachments.ToListAsync());
    }

    [Fact]
    public async Task Upload_to_a_project_by_an_admin_applies_directly()
    {
        using var t = new TestDb(Root);
        var p = await SeedProjectAsync(t, "alice");

        Assert.Equal(200, await UploadAsync(t, Root, "Project", p.Id));

        Assert.Single(await t.Db.Attachments.ToListAsync());
    }

    [Fact]
    public async Task Upload_to_an_unowned_project_is_open_to_any_editor()
    {
        using var t = new TestDb(Root);
        var na = await SeedProjectAsync(t, OwnerRef.NA);
        var blank = await SeedProjectAsync(t, "");

        Assert.Equal(200, await UploadAsync(t, Carol, "Project", na.Id));
        Assert.Equal(200, await UploadAsync(t, Carol, "Project", blank.Id));
    }

    [Fact]
    public async Task Upload_to_a_solution_still_needs_only_write()
    {
        using var t = new TestDb(Root);
        var sol = new Solution { Title = "S", Category = "Net", Summary = "s", ContentHtml = "<p>b</p>" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();

        Assert.Equal(200, await UploadAsync(t, Carol, "Solution", sol.Id));
    }

    [Fact]
    public async Task Deleting_a_project_attachment_follows_the_access_list()
    {
        using var t = new TestDb(Root);
        var p = await SeedProjectAsync(t, "alice", "bob");
        var att = await SeedAttachmentAsync(t, "Project", p.Id);

        Assert.Equal(403, await DeleteAttachmentAsync(t, Carol, att.Id));
        Assert.Empty(await t.Db.PendingChanges.ToListAsync());

        Assert.Equal(200, await DeleteAttachmentAsync(t, Bob, att.Id));
        Assert.Single(await t.Db.PendingChanges.ToListAsync());
    }

    [Fact]
    public async Task Deleting_an_unowned_project_attachment_is_open_to_any_editor()
    {
        using var t = new TestDb(Root);
        var p = await SeedProjectAsync(t, OwnerRef.NA);
        var att = await SeedAttachmentAsync(t, "Project", p.Id);

        Assert.Equal(200, await DeleteAttachmentAsync(t, Carol, att.Id));
    }

    [Fact]
    public async Task A_projects_card_approver_off_the_list_may_not_upload_or_delete()
    {
        using var t = new TestDb(Root);
        var p = await SeedProjectAsync(t, "alice", "bob");
        var att = await SeedAttachmentAsync(t, "Project", p.Id);
        t.Db.CardApprovers.Add(new CardApprover { Card = "Project", ApproverUsername = "carol" });
        await t.Db.SaveChangesAsync();

        Assert.Equal(403, await UploadAsync(t, Carol, "Project", p.Id));
        Assert.Equal(403, await DeleteAttachmentAsync(t, Carol, att.Id));
        Assert.Single(await t.Db.Attachments.ToListAsync());
    }

    [Fact]
    public async Task Linking_to_a_project_follows_its_access_list_at_either_end()
    {
        using var t = new TestDb(Root);
        var p = await SeedProjectAsync(t, "alice", "bob");
        var sol = new Solution { Title = "S", Category = "Net", Summary = "s", ContentHtml = "<p>b</p>" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();

        Assert.Equal(403, await AddLinkAsync(t, Carol, "Solution", sol.Id, "Project", p.Id));
        Assert.Equal(403, await AddLinkAsync(t, Carol, "Project", p.Id, "Solution", sol.Id));
        Assert.Empty(await t.Db.PendingChanges.ToListAsync());

        Assert.Equal(200, await AddLinkAsync(t, Bob, "Solution", sol.Id, "Project", p.Id));
        Assert.Equal(200, await AddLinkAsync(t, Root, "Project", p.Id, "Solution", sol.Id));
        Assert.Single(await t.Db.Links.ToListAsync());
    }

    [Fact]
    public async Task Unlinking_from_a_project_follows_its_access_list()
    {
        using var t = new TestDb(Root);
        var p = await SeedProjectAsync(t, "alice", "bob");
        var link = new ItemLink { FromType = "Project", FromId = p.Id, ToType = "Solution", ToId = 99 };
        t.Db.Links.Add(link);
        await t.Db.SaveChangesAsync();

        Assert.Equal(403, await DeleteLinkAsync(t, Carol, link.Id));
        Assert.Equal(200, await DeleteLinkAsync(t, Alice, link.Id));
        Assert.Equal(200, await DeleteLinkAsync(t, Root, link.Id));

        Assert.Empty(await t.Db.Links.ToListAsync());
    }

    [Fact]
    public async Task Linking_two_solutions_is_unchanged()
    {
        using var t = new TestDb(Root);
        var a = new Solution { Title = "A", Category = "Net", Summary = "s", ContentHtml = "<p>b</p>" };
        var b = new Solution { Title = "B", Category = "Net", Summary = "s", ContentHtml = "<p>b</p>" };
        t.Db.Solutions.AddRange(a, b);
        await t.Db.SaveChangesAsync();

        Assert.Equal(200, await AddLinkAsync(t, Carol, "Solution", a.Id, "Solution", b.Id));
    }

    [Fact]
    public async Task A_queued_project_upload_from_a_non_editor_is_still_approved_by_an_admin()
    {
        using var t = new TestDb(Root);
        var p = await SeedProjectAsync(t, "alice");
        using var carolDb = t.As(Carol);
        var change = await new TestServices(carolDb, Carol).Approvals.SubmitAsync(
            ApprovalService.AttachmentChangeType, "Create", "Project", p.Id, p.Name,
            new { Files = new[] { new { FileName = "a.txt", Url = "/media/a.txt", SizeBytes = 1L, ContentType = "text/plain", TextContent = (string?)null } } });

        using var rootDb = t.As(Root);
        var (ok, error) = await new TestServices(rootDb, Root).Approvals.ApproveAsync(change.Id);

        Assert.True(ok, error);
        Assert.Single(await t.As(Root).Attachments.ToListAsync());
    }

    [Fact]
    public async Task A_queued_project_link_from_a_non_editor_is_still_approved_by_an_admin()
    {
        using var t = new TestDb(Root);
        var p = await SeedProjectAsync(t, "alice");
        var sol = new Solution { Title = "S", Category = "Net", Summary = "s", ContentHtml = "<p>b</p>" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        using var carolDb = t.As(Carol);
        var change = await new TestServices(carolDb, Carol).Approvals.SubmitAsync(
            ApprovalService.LinkChangeType, "Create", "Project", p.Id, p.Name,
            new { FromType = "Project", FromId = p.Id, ToType = "Solution", ToId = sol.Id });

        using var rootDb = t.As(Root);
        var (ok, error) = await new TestServices(rootDb, Root).Approvals.ApproveAsync(change.Id);

        Assert.True(ok, error);
        Assert.Single(await t.As(Root).Links.ToListAsync());
    }

    private static async Task<Project> SeedProjectAsync(TestDb t, string owner, params string[] editors)
    {
        var p = Owned(owner, editors);
        p.Name = "Portal";
        t.Db.Projects.Add(p);
        await t.Db.SaveChangesAsync();
        return p;
    }

    private static async Task<Attachment> SeedAttachmentAsync(TestDb t, string ownerType, int ownerId)
    {
        var att = new Attachment { OwnerType = ownerType, OwnerId = ownerId, FileName = "f.txt",
            Url = FileStorageService.MediaPrefix + "f.txt", SizeBytes = 1 };
        t.Db.Attachments.Add(att);
        await t.Db.SaveChangesAsync();
        return att;
    }

    private static ActivityService Activity(AppDbContext db, IUserContext user)
        => new(db, user, NullLogger<ActivityService>.Instance);

    private static HttpRequest Form(Dictionary<string, StringValues> fields, IFormFile? file = null)
    {
        var http = new DefaultHttpContext();
        http.Request.ContentType = "multipart/form-data; boundary=x";
        var files = new FormFileCollection();
        if (file is not null) files.Add(file);
        http.Request.Form = new FormCollection(fields, files);
        return http.Request;
    }

    private static int? Status(IResult r) => (r as IStatusCodeHttpResult)?.StatusCode;

    private static async Task<int?> UploadAsync(TestDb t, IUserContext user, string ownerType, int ownerId)
    {
        var bytes = Encoding.UTF8.GetBytes("notes");
        var file = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "notes.txt")
        {
            Headers = new HeaderDictionary(), ContentType = "text/plain"
        };
        var req = Form(new() { ["ownerType"] = ownerType, ["ownerId"] = ownerId.ToString() }, file);
        using var db = t.As(user);
        var services = new TestServices(db, user);
        return Status(await ApiEndpoints.UploadAttachmentAsync(req, db, services.Storage,
            new AttachmentTextExtractor(NullLogger<AttachmentTextExtractor>.Instance), user, services.Approvals,
            Activity(db, user), default));
    }

    private static async Task<int?> DeleteAttachmentAsync(TestDb t, IUserContext user, int id)
    {
        using var db = t.As(user);
        var services = new TestServices(db, user);
        return Status(await ApiEndpoints.DeleteAttachmentAsync(id, db, services.Storage, user, services.Approvals,
            Activity(db, user), default));
    }

    private static async Task<int?> AddLinkAsync(TestDb t, IUserContext user, string fromType, int fromId,
        string toType, int toId)
    {
        var req = Form(new()
        {
            ["fromType"] = fromType, ["fromId"] = fromId.ToString(), ["toType"] = toType, ["toId"] = toId.ToString()
        });
        using var db = t.As(user);
        var services = new TestServices(db, user);
        return Status(await ApiEndpoints.AddLinkAsync(req, db, new LinkService(db), user, services.Approvals,
            Activity(db, user), default));
    }

    private static async Task<int?> DeleteLinkAsync(TestDb t, IUserContext user, int id)
    {
        using var db = t.As(user);
        var services = new TestServices(db, user);
        return Status(await ApiEndpoints.DeleteLinkAsync(id, db, new LinkService(db), user, services.Approvals,
            Activity(db, user), default));
    }
}
