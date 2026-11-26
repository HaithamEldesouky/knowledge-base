using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>Edit then approve: the approver corrects a pending change and approves the corrected
/// version in one step, still replayed as the author's change.</summary>
public class ApprovalEditTests
{
    /// <summary>A live solution with Eve's pending edit of it; returns the change id.</summary>
    private static async Task<(Solution sol, int changeId)> SeedPendingEditAsync(TestDb t, FakeUser editor)
    {
        var sol = new Solution { Title = "Live", Category = "Net", Summary = "as published", ContentHtml = "<p>body</p>" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        await new TestServices(t.Db, editor).Content.UpdateAsync("Solution", sol, s => s.Title = "Rewritten", null);
        return (sol, (await t.Db.PendingChanges.SingleAsync()).Id);
    }

    [Fact]
    public async Task ApproveEdited_applies_the_edited_version_as_one_revision_by_the_author()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var (sol, changeId) = await SeedPendingEditAsync(t, editor);
        using var adminDb = t.As(admin);
        var approvals = new TestServices(adminDb, admin).Approvals;
        var (_, item) = (await approvals.EditableAsync(changeId))!.Value;
        ((Solution)item).Summary = "corrected by the approver";

        var (ok, error) = await approvals.ApproveEditedAsync(changeId, item);

        Assert.True(ok, error);
        var fresh = await t.As(admin).Solutions.SingleAsync(s => s.Id == sol.Id);
        Assert.Equal("Rewritten", fresh.Title);
        Assert.Equal("corrected by the approver", fresh.Summary);
        Assert.Equal("Eve", fresh.UpdatedBy);
        var rev = await t.As(admin).Revisions.SingleAsync(r => r.EntityType == "Solution" && r.EntityId == sol.Id);
        Assert.Equal("Eve", rev.EditedBy);
        var change = await t.As(admin).PendingChanges.SingleAsync();
        Assert.Equal(PendingStatus.Approved, change.Status);
        Assert.Contains("corrected by the approver", change.PayloadJson);
    }

    [Fact]
    public async Task ApproveEdited_logs_the_approver_and_the_changed_fields()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var (_, changeId) = await SeedPendingEditAsync(t, editor);
        using var adminDb = t.As(admin);
        var approvals = new TestServices(adminDb, admin).Approvals;
        var (_, item) = (await approvals.EditableAsync(changeId))!.Value;
        ((Solution)item).Summary = "corrected";

        await approvals.ApproveEditedAsync(changeId, item);

        var approved = await t.As(admin).ActivityLogs.SingleAsync(a => a.Action == "Approved");
        Assert.Equal("Root", approved.UserName);
        Assert.Contains("edited by Root before approval", approved.Details);
        Assert.Contains("Summary", approved.Details);
        Assert.DoesNotContain("Title", approved.Details);
    }

    [Fact]
    public async Task ApproveEdited_tells_the_author_it_was_approved_with_edits()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var (_, changeId) = await SeedPendingEditAsync(t, editor);
        using var adminDb = t.As(admin);
        var approvals = new TestServices(adminDb, admin).Approvals;
        var (_, item) = (await approvals.EditableAsync(changeId))!.Value;
        ((Solution)item).Summary = "corrected";

        await approvals.ApproveEditedAsync(changeId, item);

        var note = await t.As(admin).Notifications.SingleAsync(n => n.Username == "eve");
        Assert.Contains("approved your solution edit", note.Text);
        Assert.Contains("with edits", note.Text);
    }

    [Fact]
    public async Task ApproveAsync_as_submitted_does_not_mention_edits()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var (_, changeId) = await SeedPendingEditAsync(t, editor);
        using var adminDb = t.As(admin);

        var (ok, error) = await new TestServices(adminDb, admin).Approvals.ApproveAsync(changeId);

        Assert.True(ok, error);
        var note = await t.As(admin).Notifications.SingleAsync(n => n.Username == "eve");
        Assert.DoesNotContain("with edits", note.Text);
        var approved = await t.As(admin).ActivityLogs.SingleAsync(a => a.Action == "Approved");
        Assert.DoesNotContain("before approval", approved.Details);
    }

    [Fact]
    public async Task EditableAsync_prefills_a_create_from_its_payload()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        await new TestServices(t.Db, editor).Content
            .CreateAsync("Solution", new Solution { Title = "Proposed", Category = "Net" }, null);
        var changeId = (await t.Db.PendingChanges.SingleAsync()).Id;
        using var adminDb = t.As(admin);
        var approvals = new TestServices(adminDb, admin).Approvals;

        var editable = await approvals.EditableAsync(changeId);

        Assert.NotNull(editable);
        var item = editable.Value.item;
        Assert.Equal("Proposed", ((Solution)item).Title);
        Assert.Equal(0, item.Id);
    }

    [Fact]
    public async Task EditableAsync_refuses_someone_who_is_not_the_cards_approver()
    {
        var editor = FakeUser.Editor("Eve");
        var other = FakeUser.Editor("Olly");
        using var t = new TestDb(editor);
        var (_, changeId) = await SeedPendingEditAsync(t, editor);
        using var otherDb = t.As(other);

        var editable = await new TestServices(otherDb, other).Approvals.EditableAsync(changeId);

        Assert.Null(editable);
    }

    [Fact]
    public async Task EditableAsync_refuses_a_deletion()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = new Solution { Title = "Live", Category = "Net" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        await new TestServices(t.Db, editor).Content.DeleteAsync("Solution", sol);
        var changeId = (await t.Db.PendingChanges.SingleAsync()).Id;
        using var adminDb = t.As(admin);

        Assert.Null(await new TestServices(adminDb, admin).Approvals.EditableAsync(changeId));
    }

    [Fact]
    public async Task ApproveEdited_keeps_the_submitted_thumbnail_and_names_the_new_title()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var (sol, changeId) = await SeedPendingEditAsync(t, editor);
        using var adminDb = t.As(admin);
        var approvals = new TestServices(adminDb, admin).Approvals;
        var (_, item) = (await approvals.EditableAsync(changeId))!.Value;
        var edited = (Solution)item!;
        edited.ThumbnailUrl = "/media/posted.png";
        edited.Title = "Retitled by the approver";

        var (ok, error) = await approvals.ApproveEditedAsync(changeId, edited);

        Assert.True(ok, error);
        var fresh = await t.As(admin).Solutions.SingleAsync(s => s.Id == sol.Id);
        Assert.Null(fresh.ThumbnailUrl);
        Assert.Equal("Retitled by the approver", fresh.Title);
        var change = await t.As(admin).PendingChanges.SingleAsync();
        Assert.Equal("Retitled by the approver", change.Title);
        Assert.DoesNotContain("ThumbnailUrl", (await t.As(admin).ActivityLogs.SingleAsync(a => a.Action == "Approved")).Details);
    }

    [Fact]
    public async Task ApproveEdited_posted_back_unchanged_reports_no_edits()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var (_, changeId) = await SeedPendingEditAsync(t, editor);
        using var adminDb = t.As(admin);
        var approvals = new TestServices(adminDb, admin).Approvals;
        var (_, item) = (await approvals.EditableAsync(changeId))!.Value;
        var posted = (Solution)item!;
        // What a browser posts back: CRLF line endings, a trailing blank, HTML re-sanitised.
        posted.Summary = posted.Summary + "\r\n";
        posted.ContentHtml = new HtmlSanitizerService().Sanitize(posted.ContentHtml + "\r\n");
        posted.Tags = null;

        var (ok, error) = await approvals.ApproveEditedAsync(changeId, posted);

        Assert.True(ok, error);
        var note = await t.As(admin).Notifications.SingleAsync(n => n.Username == "eve");
        Assert.DoesNotContain("with edits", note.Text);
        var approved = await t.As(admin).ActivityLogs.SingleAsync(a => a.Action == "Approved");
        Assert.Contains("no field changed", approved.Details);
    }

    [Fact]
    public async Task ApproveEdited_rich_text_rewritten_by_the_editor_reports_no_edits()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var (_, changeId) = await SeedPendingEditAsync(t, editor);
        using var adminDb = t.As(admin);
        var approvals = new TestServices(adminDb, admin).Approvals;
        var (_, item) = (await approvals.EditableAsync(changeId))!.Value;
        // Quill re-renders the stored "<p>body</p>" with its own markup on load.
        ((Solution)item!).ContentHtml = "<p class=\"ql-align-left\"><span>body</span></p>\n<p><br></p>";

        var (ok, error) = await approvals.ApproveEditedAsync(changeId, item);

        Assert.True(ok, error);
        var approved = await t.As(admin).ActivityLogs.SingleAsync(a => a.Action == "Approved");
        Assert.Contains("no field changed", approved.Details);
    }

    [Fact]
    public async Task ApproveEdited_ignores_the_published_flag_and_the_featured_video()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var (sol, changeId) = await SeedPendingEditAsync(t, editor);
        using var adminDb = t.As(admin);
        var approvals = new TestServices(adminDb, admin).Approvals;
        var (_, item) = (await approvals.EditableAsync(changeId))!.Value;
        item!.IsPublished = false;

        var (ok, error) = await approvals.ApproveEditedAsync(changeId, item);

        Assert.True(ok, error);
        Assert.True((await t.As(admin).Solutions.SingleAsync(s => s.Id == sol.Id)).IsPublished);
        Assert.DoesNotContain("IsPublished", ApprovalService.EditableFields["Solution"]);
        Assert.DoesNotContain("VideoUrl", ApprovalService.EditableFields["Project"]);
    }

    [Fact]
    public async Task EditableAsync_refuses_the_submitters_own_change()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        t.Db.Users.Add(new AppUser { Username = "eve", DisplayName = "Eve", PasswordHash = "x", Role = "Editor", CanRead = true, CanWrite = true });
        await t.Db.SaveChangesAsync();
        var (_, changeId) = await SeedPendingEditAsync(t, editor);
        using (var adminDb = t.As(admin))
            await new TestServices(adminDb, admin).Approvals.SetApproverAsync("Solution", "eve");
        using var eveDb = t.As(editor);

        var editable = await new TestServices(eveDb, editor).Approvals.EditableAsync(changeId);

        Assert.Null(editable);
    }

    [Fact]
    public async Task EditableAsync_returns_no_item_when_the_target_was_deleted()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var (sol, changeId) = await SeedPendingEditAsync(t, editor);
        t.Db.Solutions.Remove(sol);
        await t.Db.SaveChangesAsync();
        using var adminDb = t.As(admin);

        var editable = await new TestServices(adminDb, admin).Approvals.EditableAsync(changeId);

        Assert.NotNull(editable);
        Assert.Null(editable.Value.item);
    }
}
