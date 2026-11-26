using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>The approval lifecycle: a non-admin's write is queued, live content is untouched
/// until an admin approves, and rejecting needs a reason.</summary>
public class ApprovalTests
{
    private static async Task<Solution> SeedSolutionAsync(TestDb t, string title = "Live")
    {
        var sol = new Solution { Title = title, Category = "Net", Summary = "as published" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        return sol;
    }

    [Fact]
    public async Task Create_by_non_admin_is_queued_and_writes_nothing()
    {
        var editor = FakeUser.Editor("Eve");
        using var t = new TestDb(editor);
        var services = new TestServices(t.Db, editor);

        var outcome = await services.Content.CreateAsync("Solution", new Solution { Title = "Proposed", Category = "Net" }, null);

        Assert.Equal(SaveOutcome.PendingApproval, outcome);
        Assert.False(await t.Db.Solutions.IgnoreQueryFilters().AnyAsync(s => s.Title == "Proposed"));
        var change = await t.Db.PendingChanges.SingleAsync();
        Assert.Equal("Solution", change.ChangeType);
        Assert.Equal("Create", change.Action);
        Assert.Equal(PendingStatus.Pending, change.Status);
        Assert.Equal("Eve", change.SubmittedBy);
    }

    [Fact]
    public async Task Update_by_non_admin_leaves_the_live_item_alone()
    {
        var editor = FakeUser.Editor("Eve");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t);

        var outcome = await new TestServices(t.Db, editor).Content
            .UpdateAsync("Solution", sol, s => s.Title = "Rewritten", null);

        Assert.Equal(SaveOutcome.PendingApproval, outcome);
        var fresh = await t.As(editor).Solutions.SingleAsync(s => s.Id == sol.Id);
        Assert.Equal("Live", fresh.Title);
        Assert.Empty(await t.Db.Revisions.ToListAsync());
        var change = await t.Db.PendingChanges.SingleAsync();
        Assert.Contains("Rewritten", change.PayloadJson);
        Assert.Contains("Live", change.BeforeJson!);
    }

    [Fact]
    public async Task Delete_by_non_admin_keeps_the_item_until_approved()
    {
        var editor = FakeUser.Editor("Eve");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t);

        var outcome = await new TestServices(t.Db, editor).Content.DeleteAsync("Solution", sol);

        Assert.Equal(SaveOutcome.PendingApproval, outcome);
        Assert.True(await t.Db.Solutions.AnyAsync(s => s.Id == sol.Id));
        Assert.Equal("Delete", (await t.Db.PendingChanges.SingleAsync()).Action);
    }

    [Fact]
    public async Task Admin_writes_apply_immediately()
    {
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(admin);
        var sol = new Solution { Title = "Direct", Category = "Net" };

        var outcome = await new TestServices(t.Db, admin).Content.CreateAsync("Solution", sol, null);

        Assert.Equal(SaveOutcome.Applied, outcome);
        Assert.True(sol.Id > 0);
        Assert.Empty(await t.Db.PendingChanges.ToListAsync());
    }

    [Fact]
    public async Task Restore_by_non_admin_is_queued_and_leaves_the_live_item_alone()
    {
        var editor = FakeUser.Editor("Eve");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t, "Original");
        var revisions = new RevisionService(t.Db);
        t.Db.Revisions.Add(new Revision
        {
            EntityType = "Solution",
            EntityId = sol.Id,
            Title = "Original",
            SnapshotJson = revisions.Serialize("Solution", sol),
            EditedBy = "Eve",
            EditedAt = DateTime.UtcNow
        });
        await t.Db.SaveChangesAsync();
        sol.Title = "Changed";
        await t.Db.SaveChangesAsync();
        var revision = await t.Db.Revisions.SingleAsync();

        var outcome = await new TestServices(t.Db, editor).Content
            .UpdateAsync("Solution", sol, e => revisions.Apply("Solution", e, revision.SnapshotJson), null);

        Assert.Equal(SaveOutcome.PendingApproval, outcome);
        var fresh = await t.As(editor).Solutions.SingleAsync(s => s.Id == sol.Id);
        Assert.Equal("Changed", fresh.Title);
        var change = await t.Db.PendingChanges.SingleAsync();
        Assert.Contains("Original", change.PayloadJson);
    }

    [Fact]
    public async Task Restore_by_admin_applies_directly()
    {
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(admin);
        var sol = await SeedSolutionAsync(t, "Original");
        var revisions = new RevisionService(t.Db);
        t.Db.Revisions.Add(new Revision
        {
            EntityType = "Solution",
            EntityId = sol.Id,
            Title = "Original",
            SnapshotJson = revisions.Serialize("Solution", sol),
            EditedBy = "Root",
            EditedAt = DateTime.UtcNow
        });
        await t.Db.SaveChangesAsync();
        sol.Title = "Changed";
        await t.Db.SaveChangesAsync();
        var revision = await t.Db.Revisions.SingleAsync();

        var outcome = await new TestServices(t.Db, admin).Content
            .UpdateAsync("Solution", sol, e => revisions.Apply("Solution", e, revision.SnapshotJson), null);

        Assert.Equal(SaveOutcome.Applied, outcome);
        var fresh = await t.As(admin).Solutions.SingleAsync(s => s.Id == sol.Id);
        Assert.Equal("Original", fresh.Title);
        Assert.Empty(await t.Db.PendingChanges.ToListAsync());
    }

    [Fact]
    public async Task Approving_a_create_keeps_it_a_draft_and_credits_the_author()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        await new TestServices(t.Db, editor).Content
            .CreateAsync("Solution", new Solution { Title = "Proposed", Category = "Net", IsPublished = false }, null);
        var changeId = (await t.Db.PendingChanges.SingleAsync()).Id;

        using var adminDb = t.As(admin);
        var (ok, error) = await new TestServices(adminDb, admin).Approvals.ApproveAsync(changeId);

        Assert.True(ok, error);
        var saved = await t.As(admin).Solutions.SingleAsync(s => s.Title == "Proposed");
        Assert.False(saved.IsPublished);
        Assert.Equal("Eve", saved.CreatedBy);
        Assert.Equal(PendingStatus.Approved, (await t.As(admin).PendingChanges.SingleAsync()).Status);
    }

    [Fact]
    public async Task Approving_an_update_applies_it_and_captures_a_revision()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t);
        await new TestServices(t.Db, editor).Content.UpdateAsync("Solution", sol, s => s.Title = "Rewritten", null);
        var changeId = (await t.Db.PendingChanges.SingleAsync()).Id;

        using var adminDb = t.As(admin);
        var (ok, error) = await new TestServices(adminDb, admin).Approvals.ApproveAsync(changeId);

        Assert.True(ok, error);
        var fresh = await t.As(admin).Solutions.SingleAsync(s => s.Id == sol.Id);
        Assert.Equal("Rewritten", fresh.Title);
        Assert.Equal("Eve", fresh.UpdatedBy);
        var rev = await t.As(admin).Revisions.SingleAsync(r => r.EntityType == "Solution" && r.EntityId == sol.Id);
        Assert.Contains("Live", rev.SnapshotJson);
    }

    [Fact]
    public async Task Approving_a_delete_removes_the_item()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t);
        await new TestServices(t.Db, editor).Content.DeleteAsync("Solution", sol);
        var changeId = (await t.Db.PendingChanges.SingleAsync()).Id;

        using var adminDb = t.As(admin);
        var (ok, error) = await new TestServices(adminDb, admin).Approvals.ApproveAsync(changeId);

        Assert.True(ok, error);
        Assert.False(await t.As(admin).Solutions.AnyAsync(s => s.Id == sol.Id));
    }

    [Fact]
    public async Task Rejecting_needs_a_reason_and_changes_nothing()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t);
        await new TestServices(t.Db, editor).Content.UpdateAsync("Solution", sol, s => s.Title = "Rewritten", null);
        var changeId = (await t.Db.PendingChanges.SingleAsync()).Id;

        using var adminDb = t.As(admin);
        var approvals = new TestServices(adminDb, admin).Approvals;
        var blank = await approvals.RejectAsync(changeId, "   ");
        var given = await approvals.RejectAsync(changeId, "Wrong category");

        Assert.False(blank.ok);
        Assert.True(given.ok, given.error);
        var change = await t.As(admin).PendingChanges.SingleAsync();
        Assert.Equal(PendingStatus.Rejected, change.Status);
        Assert.Equal("Wrong category", change.Reason);
        Assert.Equal("Root", change.ReviewedBy);
        Assert.Equal("Live", (await t.As(admin).Solutions.SingleAsync(s => s.Id == sol.Id)).Title);
    }

    [Fact]
    public async Task A_new_submission_supersedes_the_one_pending_for_that_item()
    {
        var editor = FakeUser.Editor("Eve");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t);
        var services = new TestServices(t.Db, editor);

        await services.Content.UpdateAsync("Solution", sol, s => s.Summary = "first try", null);
        await services.Content.UpdateAsync("Solution", sol, s => s.Summary = "second try", null);

        var changes = await t.Db.PendingChanges.OrderBy(c => c.Id).ToListAsync();
        Assert.Equal(2, changes.Count);
        Assert.Equal(PendingStatus.Superseded, changes[0].Status);
        Assert.Equal(PendingStatus.Pending, changes[1].Status);
        Assert.Single(await services.Approvals.PendingAsync());
    }

    [Fact]
    public async Task Attachment_comment_and_link_changes_are_queued_and_replayed()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t);
        var approvals = new TestServices(t.Db, editor).Approvals;

        await approvals.SubmitAsync("Attachment", "Create", "Solution", sol.Id, "notes.txt",
            new { FileName = "notes.txt", Url = "/media/x.txt", SizeBytes = 12L, ContentType = "text/plain", TextContent = "hello" });
        await approvals.SubmitAsync("Comment", "Create", "Solution", sol.Id, sol.Title, new { Body = "a note" });

        // A note or an attachment never supersedes another change, so both are still pending.
        var pending = await approvals.PendingAsync();
        Assert.Equal(2, pending.Count);

        using var adminDb = t.As(admin);
        var adminApprovals = new TestServices(adminDb, admin).Approvals;
        foreach (var change in pending)
        {
            var (ok, error) = await adminApprovals.ApproveAsync(change.Id);
            Assert.True(ok, error);
        }

        var comment = await t.As(admin).Comments.SingleAsync();
        Assert.Equal("a note", comment.Body);
        Assert.Equal("Eve", comment.Author);
        Assert.Equal("notes.txt", (await t.As(admin).Attachments.SingleAsync()).FileName);
    }

    [Fact]
    public async Task Pending_items_are_flagged_for_the_badge()
    {
        var editor = FakeUser.Editor("Eve");
        using var t = new TestDb(editor);
        var pendingItem = await SeedSolutionAsync(t, "Being edited");
        var untouched = await SeedSolutionAsync(t, "Left alone");
        var services = new TestServices(t.Db, editor);
        await services.Content.UpdateAsync("Solution", pendingItem, s => s.Title = "New name", null);

        var flagged = await services.Approvals.PendingIdsAsync("Solution", new[] { pendingItem.Id, untouched.Id });

        Assert.Contains(pendingItem.Id, flagged);
        Assert.DoesNotContain(untouched.Id, flagged);
        Assert.True((await services.Content.LoadPanelsAsync("Solution", pendingItem.Id)).HasPendingChange);
        Assert.False((await services.Content.LoadPanelsAsync("Solution", untouched.Id)).HasPendingChange);
    }

    [Fact]
    public async Task Public_readers_still_see_only_the_approved_version()
    {
        var editor = FakeUser.Editor("Eve");
        var reader = FakeUser.Viewer("Reader");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t);
        await new TestServices(t.Db, editor).Content
            .UpdateAsync("Solution", sol, s => { s.Title = "Draft rewrite"; s.IsPublished = false; }, null);

        var asRead = await t.As(reader).Solutions.SingleAsync(s => s.Id == sol.Id);

        Assert.Equal("Live", asRead.Title);
        Assert.True(asRead.IsPublished);
    }

    [Fact]
    public async Task Approval_decisions_are_written_to_the_activity_log()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t);
        await new TestServices(t.Db, editor).Content.UpdateAsync("Solution", sol, s => s.Title = "Rewritten", null);
        var changeId = (await t.Db.PendingChanges.SingleAsync()).Id;

        using var adminDb = t.As(admin);
        await new TestServices(adminDb, admin).Approvals.ApproveAsync(changeId);

        var log = await t.As(admin).ActivityLogs.ToListAsync();
        Assert.Contains(log, a => a.Action == "Submitted" && a.UserName == "Eve");
        var approved = Assert.Single(log, a => a.Action == "Approved");
        Assert.Equal("Root", approved.UserName);
        Assert.Contains("Eve", approved.Details);
    }

    [Fact]
    public async Task Submitting_notifies_every_admin()
    {
        var editor = FakeUser.Editor("Eve");
        using var t = new TestDb(editor);
        t.Db.Users.Add(new AppUser { Username = "root", DisplayName = "Root", Role = "Admin", PasswordHash = "x" });
        t.Db.Users.Add(new AppUser { Username = "eve", DisplayName = "Eve", Role = "Editor", PasswordHash = "x" });
        await t.Db.SaveChangesAsync();
        var sol = await SeedSolutionAsync(t);

        await new TestServices(t.Db, editor).Content.UpdateAsync("Solution", sol, s => s.Title = "Rewritten", null);

        var notes = await t.Db.Notifications.ToListAsync();
        Assert.Single(notes);
        Assert.Equal("root", notes[0].Username);
        Assert.Contains("approval", notes[0].Text);
    }

    [Fact]
    public async Task Approving_tells_the_author()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t);
        await new TestServices(t.Db, editor).Content.UpdateAsync("Solution", sol, s => s.Title = "Rewritten", null);
        var changeId = (await t.Db.PendingChanges.SingleAsync()).Id;

        using var adminDb = t.As(admin);
        await new TestServices(adminDb, admin).Approvals.ApproveAsync(changeId);

        var note = await t.As(admin).Notifications.SingleAsync(n => n.Username == "eve");
        Assert.Contains("approved", note.Text);
    }

    [Fact]
    public async Task A_featured_video_waits_for_approval_like_any_other_field()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var project = new Project { Name = "SCVMM" };
        t.Db.Projects.Add(project);
        await t.Db.SaveChangesAsync();

        await new TestServices(t.Db, editor).Content.UpdateAsync("Project", project, p =>
        {
            p.VideoUrl = "/media/walkthrough.mp4";
            p.VideoTranscript = "Open the console";
            p.VideoDurationSeconds = 150;
        }, null);
        Assert.Null((await t.As(admin).Projects.SingleAsync()).VideoUrl);
        using var adminDb = t.As(admin);
        var (ok, error) = await new TestServices(adminDb, admin).Approvals.ApproveAsync((await t.Db.PendingChanges.SingleAsync()).Id);

        Assert.True(ok, error);
        var live = await t.As(admin).Projects.SingleAsync();
        Assert.Equal("/media/walkthrough.mp4", live.VideoUrl);
        Assert.Equal("Open the console", live.VideoTranscript);
        Assert.Equal(150, live.VideoDurationSeconds);
    }
}
