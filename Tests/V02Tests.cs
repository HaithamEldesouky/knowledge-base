using System.Text;
using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;

namespace Tests;

/// <summary>V02: one presenter labels a pending change, and the queue, the bells and the mails all
/// read it from there — the kind in prose ("note", "task report"), the item the change is on, and
/// the detail that names it (the files of an upload, the two ends of a link). No label anywhere
/// says "comment", a raw type like "taskreport", a file name where the item belongs, or JSON.</summary>
public class V02Tests
{
    private static PendingChange Change(string changeType, string action, string title = "Runbook X",
        string payload = "{}") =>
        new() { Id = 1, ChangeType = changeType, Action = action, TargetType = "Solution", TargetId = 3,
            Title = title, PayloadJson = payload };

    private static string FilesPayload(params string[] names)
        => "{\"Files\":[" + string.Join(",",
            names.Select(n => $"{{\"FileName\":\"{n}\",\"Url\":\"/media/{n}\",\"SizeBytes\":13}}")) + "]}";

    [Theory]
    [InlineData("Comment", "Create", "new note")]
    [InlineData("Comment", "Delete", "note deletion")]
    [InlineData("TaskReport", "Update", "task report edit")]
    [InlineData("TaskReport", "Create", "new task report")]
    [InlineData("Solution", "Delete", "solution deletion")]
    [InlineData("Attachment", "Create", "new attachment")]
    [InlineData("Link", "Delete", "link deletion")]
    public void Describe_names_the_kind_in_prose(string changeType, string action, string expected)
        => Assert.Equal(expected, ApprovalService.Describe(Change(changeType, action)));

    [Fact]
    public void KindName_never_leaks_a_raw_type_or_the_word_comment()
    {
        Assert.Equal("note", ApprovalService.KindName("Comment"));
        Assert.Equal("task report", ApprovalService.KindName("TaskReport"));
        Assert.Equal("Task report", ApprovalService.TypeName("TaskReport"));
    }

    [Fact]
    public void Summary_names_an_items_own_change_by_the_item()
    {
        Assert.Equal("task report edit “Weekly report”",
            ApprovalService.Summary(Change("TaskReport", "Update", "Weekly report")));
        Assert.Equal("new note on “Runbook X”", ApprovalService.Summary(Change("Comment", "Create")));
    }

    [Fact]
    public void Summary_names_an_upload_by_its_files_and_the_item_it_lands_on()
    {
        var one = Change("Attachment", "Create", "Runbook X", FilesPayload("config-Z.txt"));
        var several = Change("Attachment", "Create", "Runbook X", FilesPayload("a.txt", "b.txt", "c.txt"));

        Assert.Equal("new attachment “config-Z.txt” on “Runbook X”", ApprovalService.Summary(one));
        Assert.Equal("new attachment “a.txt” and 2 more on “Runbook X”", ApprovalService.Summary(several));
        Assert.Equal("Runbook X", ApprovalService.SubjectOf(one));
        Assert.Equal("New attachment “config-Z.txt”", ApprovalService.Headline(one));
    }

    [Fact]
    public void Summary_still_reads_an_attachment_change_queued_before_the_item_became_its_title()
    {
        // The old shape: Title is the file name, and a removal carried only the attachment id.
        var legacyUpload = Change("Attachment", "Create", "config-Z.txt",
            "{\"FileName\":\"config-Z.txt\",\"Url\":\"/media/x.txt\",\"SizeBytes\":13}");
        var legacyRemoval = Change("Attachment", "Delete", "runbook-X.txt", "{\"AttachmentId\":7}");

        Assert.Equal("new attachment “config-Z.txt”", ApprovalService.Summary(legacyUpload));
        Assert.Equal("attachment deletion “runbook-X.txt”", ApprovalService.Summary(legacyRemoval));
    }

    [Fact]
    public void FilesLine_lists_the_files_instead_of_the_payload_json()
    {
        var one = Change("Attachment", "Create", "Runbook X", FilesPayload("config-Z.txt"));
        var several = Change("Attachment", "Create", "Runbook X", FilesPayload("a.txt", "b.txt"));

        Assert.Equal("config-Z.txt (13 B)", ApprovalService.FilesLine(one));
        Assert.Equal("2 files: a.txt (13 B), b.txt (13 B)", ApprovalService.FilesLine(several));
        Assert.Null(ApprovalService.FilesLine(Change("Comment", "Create")));
        Assert.DoesNotContain("SizeBytes", ApprovalService.FilesLine(several));
    }

    [Fact]
    public async Task SummaryAsync_names_a_links_two_ends_once_each()
    {
        var editor = FakeUser.Editor("Eve");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t, "Solution Z");
        var report = new TaskReport { Title = "Weekly report", Category = "Ops", Summary = "s", OwnerUsername = "N/A" };
        t.Db.TaskReports.Add(report);
        await t.Db.SaveChangesAsync();
        var approvals = new TestServices(t.Db, editor).Approvals;
        var change = await approvals.SubmitAsync(ApprovalService.LinkChangeType, "Create", "Solution", sol.Id, sol.Title,
            new { FromType = "Solution", FromId = sol.Id, ToType = "TaskReport", ToId = report.Id });

        var summary = await approvals.SummaryAsync(change);

        Assert.Equal("new link between Solution “Solution Z” and Task report “Weekly report”", summary);
        Assert.DoesNotContain("Solution Solution Z", summary);
    }

    [Fact]
    public async Task A_link_deletion_names_the_item_it_was_filed_on_whichever_way_it_is_decided()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t, "Solution X");
        var other = await SeedSolutionAsync(t, "Solution Y");

        // Approved: /api/links/{id}/delete queues only the link's id, so the payload names neither
        // end — the card the change was filed on has to carry the item's name.
        Assert.Equal("Root approved your link deletion on “Solution X”",
            await DecideLinkDeletionAsync(t, editor, admin, sol, other, approve: true));

        Assert.Equal("Root rejected your link deletion on “Solution X” — not needed",
            await DecideLinkDeletionAsync(t, editor, admin, sol, other, approve: false));
    }

    [Fact]
    public async Task A_link_deletion_closed_by_its_items_deletion_still_names_the_item()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t, "Solution X");
        var other = await SeedSolutionAsync(t, "Solution Y");
        await SubmitLinkDeletionAsync(t, editor, sol, other);

        using var adminDb = t.As(admin);
        var live = await adminDb.Solutions.SingleAsync(s => s.Id == sol.Id);
        await new TestServices(adminDb, admin).Content.DeleteAsync("Solution", live);

        var bell = await t.As(admin).Notifications.SingleAsync(n => n.Username == "eve");
        Assert.Contains("Root closed your link deletion on “Solution X” — ", bell.Text);
    }

    /// <summary>Queue the removal of a link between the two solutions the way
    /// <c>/api/links/{id}/delete</c> does: filed on the first one's card, carrying only the link id.</summary>
    private static async Task<PendingChange> SubmitLinkDeletionAsync(TestDb t, IUserContext editor,
        Solution filedOn, Solution otherEnd)
    {
        var link = new ItemLink { FromType = "Solution", FromId = filedOn.Id, ToType = "Solution",
            ToId = otherEnd.Id, CreatedBy = editor.Name };
        t.Db.Links.Add(link);
        await t.Db.SaveChangesAsync();
        return await new TestServices(t.Db, editor).Approvals.SubmitAsync(ApprovalService.LinkChangeType, "Delete",
            "Solution", filedOn.Id, filedOn.Title, new { LinkId = link.Id });
    }

    /// <summary>Queue a link deletion and decide it as the admin; returns the author's bell text.</summary>
    private static async Task<string> DecideLinkDeletionAsync(TestDb t, IUserContext editor, IUserContext admin,
        Solution filedOn, Solution otherEnd, bool approve)
    {
        var change = await SubmitLinkDeletionAsync(t, editor, filedOn, otherEnd);

        using var adminDb = t.As(admin);
        var approvals = new TestServices(adminDb, admin).Approvals;
        var (ok, error) = approve
            ? await approvals.ApproveAsync(change.Id)
            : await approvals.RejectAsync(change.Id, "not needed");

        Assert.True(ok, error);
        using var read = t.As(admin);
        return (await read.Notifications.Where(n => n.Username == "eve").OrderBy(n => n.Id).LastAsync()).Text;
    }

    [Fact]
    public async Task An_upload_is_queued_under_the_item_and_its_bells_name_the_file()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t, "Runbook X");
        t.Db.Users.Add(new AppUser { Username = "root", DisplayName = "Root", PasswordHash = "x", Role = "Admin" });
        await t.Db.SaveChangesAsync();

        Assert.Equal(200, await UploadAsync(t, editor, sol.Id));

        var change = await t.Db.PendingChanges.SingleAsync();
        Assert.Equal("Runbook X", change.Title);
        var submitted = await t.As(admin).Notifications.SingleAsync(n => n.Username == "root");
        Assert.Contains("new attachment “notes.txt” on “Runbook X”", submitted.Text);

        using var adminDb = t.As(admin);
        var (ok, error) = await new TestServices(adminDb, admin).Approvals.ApproveAsync(change.Id);

        Assert.True(ok, error);
        var bell = await t.As(admin).Notifications.SingleAsync(n => n.Username == "eve");
        Assert.Equal("Root approved your new attachment “notes.txt” on “Runbook X”", bell.Text);
    }

    [Fact]
    public async Task An_attachment_removal_is_queued_under_the_item_and_names_the_file()
    {
        var editor = FakeUser.Editor("Eve");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t, "Runbook X");
        var att = new Attachment { OwnerType = "Solution", OwnerId = sol.Id, FileName = "config-Z.txt",
            Url = FileStorageService.MediaPrefix + "x.txt", SizeBytes = 13 };
        t.Db.Attachments.Add(att);
        await t.Db.SaveChangesAsync();
        var services = new TestServices(t.Db, editor);

        await ApiEndpoints.DeleteAttachmentAsync(att.Id, t.Db, services.Storage, editor, services.Approvals,
            new ActivityService(t.Db, editor, NullLogger<ActivityService>.Instance), default);

        var change = await t.Db.PendingChanges.SingleAsync();
        Assert.Equal("Runbook X", change.Title);
        Assert.Equal("attachment deletion “config-Z.txt” on “Runbook X”", ApprovalService.Summary(change));
    }

    [Fact]
    public async Task A_rejection_bell_names_the_note_the_item_and_the_reason()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t, "Runbook X");
        var change = await new TestServices(t.Db, editor).Approvals
            .SubmitAsync(ApprovalService.CommentChangeType, "Create", "Solution", sol.Id, sol.Title, new { Body = "a note" });

        using var adminDb = t.As(admin);
        var (ok, error) = await new TestServices(adminDb, admin).Approvals.RejectAsync(change.Id, "not needed");

        Assert.True(ok, error);
        var bell = await t.As(admin).Notifications.SingleAsync(n => n.Username == "eve");
        Assert.Equal("Root rejected your new note on “Runbook X” — not needed", bell.Text);
    }

    [Fact]
    public async Task Approving_with_edits_is_recorded_on_the_change()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t, "Runbook X");
        await new TestServices(t.Db, editor).Content.UpdateAsync("Solution", sol, s => s.Title = "Rewritten", null);
        var changeId = (await t.Db.PendingChanges.SingleAsync()).Id;
        using var adminDb = t.As(admin);
        var approvals = new TestServices(adminDb, admin).Approvals;
        var (_, item) = (await approvals.EditableAsync(changeId))!.Value;
        ((Solution)item!).Summary = "corrected by the approver";

        var (ok, error) = await approvals.ApproveEditedAsync(changeId, item);

        Assert.True(ok, error);
        var change = await t.As(admin).PendingChanges.SingleAsync();
        Assert.True(change.EditedBeforeApproval);
    }

    [Fact]
    public async Task Approving_as_submitted_is_not_recorded_as_edited()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t, "Runbook X");
        await new TestServices(t.Db, editor).Content.UpdateAsync("Solution", sol, s => s.Title = "Rewritten", null);
        var changeId = (await t.Db.PendingChanges.SingleAsync()).Id;

        using var adminDb = t.As(admin);
        var (ok, error) = await new TestServices(adminDb, admin).Approvals.ApproveAsync(changeId);

        Assert.True(ok, error);
        Assert.False((await t.As(admin).PendingChanges.SingleAsync()).EditedBeforeApproval);
    }

    [Fact]
    public async Task Closing_a_link_on_another_card_names_the_end_that_was_deleted()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var kept = await SeedSolutionAsync(t, "Solution Y");
        var doomed = await SeedSolutionAsync(t, "Solution X");
        // Filed on the surviving card, but pointing at the one about to go.
        await new TestServices(t.Db, editor).Approvals.SubmitAsync(ApprovalService.LinkChangeType, "Create",
            "Solution", kept.Id, kept.Title,
            new { FromType = "Solution", FromId = doomed.Id, ToType = "Solution", ToId = kept.Id });

        using var adminDb = t.As(admin);
        var live = await adminDb.Solutions.SingleAsync(s => s.Id == doomed.Id);
        await new TestServices(adminDb, admin).Content.DeleteAsync("Solution", live);

        var change = await t.As(admin).PendingChanges.SingleAsync();
        Assert.Equal("the linked item “Solution X” was deleted", change.Reason);
        var bell = await t.As(admin).Notifications.SingleAsync(n => n.Username == "eve");
        Assert.Contains("closed your new link between", bell.Text);
        Assert.Contains("Solution “Solution Y”", bell.Text);
        Assert.DoesNotContain("— item deleted", bell.Text);
    }

    [Fact]
    public async Task A_superseded_bell_names_the_item_not_the_raw_title_of_a_file()
    {
        var editor = FakeUser.Editor("Eve");
        var other = FakeUser.Editor("Otto");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t, "Runbook X");
        await new TestServices(t.Db, editor).Content.UpdateAsync("Solution", sol, s => s.Summary = "mine", null);

        using var otherDb = t.As(other);
        var live = await otherDb.Solutions.SingleAsync(s => s.Id == sol.Id);
        await new TestServices(otherDb, other).Content.UpdateAsync("Solution", live, s => s.Summary = "theirs", null);

        var bell = await t.As(FakeUser.Admin("Root")).Notifications.SingleAsync(n => n.Username == "eve");
        Assert.Contains("submitted a newer change to “Runbook X”", bell.Text);
    }

    private static async Task<Solution> SeedSolutionAsync(TestDb t, string title)
    {
        var sol = new Solution { Title = title, Category = "Net", Summary = "s", ContentHtml = "<p>body</p>" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        return sol;
    }

    /// <summary>Upload one file through /api/attachments as <paramref name="user"/>; returns the
    /// handler's status code (200 when it took the file, queued or applied).</summary>
    private static async Task<int?> UploadAsync(TestDb t, IUserContext user, int solutionId)
    {
        var bytes = Encoding.UTF8.GetBytes("notes");
        var file = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "notes.txt")
        {
            Headers = new HeaderDictionary(), ContentType = "text/plain"
        };
        var http = new DefaultHttpContext();
        http.Request.ContentType = "multipart/form-data; boundary=x";
        http.Request.Form = new FormCollection(new Dictionary<string, StringValues>
        {
            ["ownerType"] = "Solution", ["ownerId"] = solutionId.ToString()
        }, new FormFileCollection { file });

        var services = new TestServices(t.Db, user);
        var result = await ApiEndpoints.UploadAttachmentAsync(http.Request, t.Db, services.Storage,
            new AttachmentTextExtractor(NullLogger<AttachmentTextExtractor>.Instance), user, services.Approvals,
            new ActivityService(t.Db, user, NullLogger<ActivityService>.Instance), default);
        return (result as IStatusCodeHttpResult)?.StatusCode;
    }
}
