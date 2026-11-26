using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

/// <summary>W01 (#340): the last wording and closing gaps around link, note and attachment changes.
/// A link deletion names both ends and is closed when either goes; a closure names the deleted end
/// by its title and says "closed" in the bell as the mail does; a note, attachment or link deletion
/// leaves its item standing, so the author's bell still opens it; a note deletion names its note;
/// and the item-added mail says "task report", not "taskreport".</summary>
public class W01Tests
{
    /// <summary>Captures every mail instead of sending it.</summary>
    private sealed class RecordingEmail : EmailService
    {
        public List<(string Subject, string Body)> Sent { get; } = new();
        public RecordingEmail(AppDbContext db) : base(db, new HttpContextAccessor(), NullLogger<EmailService>.Instance) { }

        public override Task<(bool ok, string? error)> SendAsync(string subject, string htmlBody, string? recipientsOverride = null)
        {
            Sent.Add((subject, htmlBody));
            return Task.FromResult<(bool, string?)>((true, null));
        }
    }

    private static readonly FakeUser Eve = FakeUser.Editor("Eve");
    private static readonly FakeUser Root = FakeUser.Admin("Root");

    [Fact]
    public async Task A_link_deletion_filed_on_the_surviving_item_is_closed_when_the_other_end_is_deleted()
    {
        using var t = new TestDb(Eve);
        var kept = await SeedSolutionAsync(t, "Solution Y");
        var doomed = await SeedSolutionAsync(t, "Solution X");
        await QueueLinkDeletionAsync(t, kept, doomed);

        await DeleteAsync(t, doomed);

        var change = await t.As(Root).PendingChanges.SingleAsync();
        Assert.Equal(PendingStatus.Rejected, change.Status);
        Assert.Equal("the linked item “Solution X” was deleted", change.Reason);
    }

    [Fact]
    public async Task Approving_a_link_deletion_whose_link_is_already_gone_reports_it_and_stays_pending()
    {
        using var t = new TestDb(Eve);
        var kept = await SeedSolutionAsync(t, "Solution Y");
        var doomed = await SeedSolutionAsync(t, "Solution X");
        // The shape queued before #340: only the link's id, so a deletion of an end can't find it.
        var link = new ItemLink { FromType = "Solution", FromId = kept.Id, ToType = "Solution", ToId = doomed.Id, CreatedBy = "Eve" };
        t.Db.Links.Add(link);
        await t.Db.SaveChangesAsync();
        var change = await new TestServices(t.Db, Eve).Approvals.SubmitAsync(ApprovalService.LinkChangeType, "Delete",
            "Solution", kept.Id, kept.Title, new { LinkId = link.Id });
        t.Db.Links.Remove(link);
        await t.Db.SaveChangesAsync();

        using var adminDb = t.As(Root);
        var (ok, error) = await new TestServices(adminDb, Root).Approvals.ApproveAsync(change.Id);

        Assert.False(ok);
        Assert.Equal("That link has already been removed.", error);
        Assert.Equal(PendingStatus.Pending, (await t.As(Root).PendingChanges.SingleAsync()).Status);
    }

    [Fact]
    public async Task A_closure_names_the_deleted_end_by_its_title_and_says_closed()
    {
        using var t = new TestDb(Eve);
        var kept = await SeedSolutionAsync(t, "Solution Y");
        var doomed = await SeedSolutionAsync(t, "Lima Partner");
        await new TestServices(t.Db, Eve).Approvals.SubmitAsync(ApprovalService.LinkChangeType, "Create",
            "Solution", kept.Id, kept.Title,
            new { FromType = "Solution", FromId = doomed.Id, ToType = "Solution", ToId = kept.Id });

        await DeleteAsync(t, doomed);

        var bell = await t.As(Root).Notifications.SingleAsync(n => n.Username == "eve");
        Assert.StartsWith("Root closed your new link between Solution “Lima Partner” and Solution “Solution Y”", bell.Text);
        Assert.DoesNotContain("#", bell.Text);
        Assert.DoesNotContain("rejected", bell.Text);
    }

    [Fact]
    public async Task A_closed_link_filed_on_the_surviving_item_links_the_bell_to_that_item()
    {
        using var t = new TestDb(Eve);
        var kept = await SeedSolutionAsync(t, "Solution Y");
        var doomed = await SeedSolutionAsync(t, "Solution X");
        await QueueLinkDeletionAsync(t, kept, doomed);

        await DeleteAsync(t, doomed);

        var bell = await t.As(Root).Notifications.SingleAsync(n => n.Username == "eve");
        Assert.Equal(ContentTypes.DetailsUrl("Solution", kept.Id), bell.Url);
    }

    [Fact]
    public async Task Approving_a_note_deletion_links_the_bell_to_the_item_that_still_exists()
    {
        using var t = new TestDb(Eve);
        var sol = await SeedSolutionAsync(t, "Runbook X");
        var note = new Comment { ItemType = "Solution", ItemId = sol.Id, Author = "Eve", Body = "restart the agent" };
        t.Db.Comments.Add(note);
        await t.Db.SaveChangesAsync();
        var change = await new TestServices(t.Db, Eve).Approvals.SubmitAsync(ApprovalService.CommentChangeType, "Delete",
            "Solution", sol.Id, sol.Title, new { CommentId = note.Id, note.Body });

        using var adminDb = t.As(Root);
        var (ok, error) = await new TestServices(adminDb, Root).Approvals.ApproveAsync(change.Id);

        Assert.True(ok, error);
        var bell = await t.As(Root).Notifications.SingleAsync(n => n.Username == "eve");
        Assert.Equal(ContentTypes.DetailsUrl("Solution", sol.Id), bell.Url);
        Assert.Equal("Root approved your note deletion “restart the agent” on “Runbook X”", bell.Text);
    }

    [Fact]
    public async Task Approving_a_link_deletion_names_both_ends_and_links_to_the_item()
    {
        using var t = new TestDb(Eve);
        var sol = await SeedSolutionAsync(t, "Solution X");
        var other = await SeedSolutionAsync(t, "Solution Y");
        var change = await QueueLinkDeletionAsync(t, sol, other);

        using var adminDb = t.As(Root);
        var (ok, error) = await new TestServices(adminDb, Root).Approvals.ApproveAsync(change.Id);

        Assert.True(ok, error);
        var bell = await t.As(Root).Notifications.SingleAsync(n => n.Username == "eve");
        Assert.Equal("Root approved your link deletion between Solution “Solution X” and Solution “Solution Y”", bell.Text);
        Assert.Equal(ContentTypes.DetailsUrl("Solution", sol.Id), bell.Url);
        Assert.Empty(t.As(Root).Links);
    }

    [Fact]
    public void A_note_deletion_is_named_by_its_text()
    {
        var change = new PendingChange { Id = 1, ChangeType = ApprovalService.CommentChangeType, Action = "Delete",
            TargetType = "Solution", TargetId = 3, Title = "Runbook X",
            PayloadJson = "{\"CommentId\":4,\"Body\":\"  restart\\nthe agent  \"}" };

        Assert.Equal("Note deletion “restart the agent”", ApprovalService.Headline(change));
        Assert.Equal("note deletion “restart the agent” on “Runbook X”", ApprovalService.Summary(change));
    }

    [Fact]
    public async Task A_link_deletion_in_the_queue_names_its_other_end()
    {
        using var t = new TestDb(Eve);
        var sol = await SeedSolutionAsync(t, "Solution X");
        var other = await SeedSolutionAsync(t, "Solution Y");
        var change = await QueueLinkDeletionAsync(t, sol, other);

        var lines = await ApprovalService.LinkSummariesAsync(t.Db, new[] { change });

        Assert.Equal("Link: Solution “Solution X” ↔ Solution “Solution Y”", lines[change.Id]);
    }

    [Fact]
    public async Task The_item_added_mail_names_the_type_as_a_reader_reads_it()
    {
        using var t = new TestDb(Eve);
        var email = new RecordingEmail(t.Db);

        await email.NotifyContentChangeAsync("TaskReport", "Weekly report", "created", "Eve", "/TaskReports/Details/1");

        var (subject, body) = Assert.Single(email.Sent);
        Assert.Equal("New task report added — Weekly report", subject);
        Assert.Contains("A task report was just", body);
        Assert.DoesNotContain("taskreport", subject + body, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<Solution> SeedSolutionAsync(TestDb t, string title)
    {
        var sol = new Solution { Title = title, Category = "Net", Summary = "s", ContentHtml = "<p>body</p>" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        return sol;
    }

    /// <summary>Queue the removal of a link the way <c>/api/links/{id}/delete</c> does since #340:
    /// filed on <paramref name="filedOn"/>'s card, carrying the link's id and both its ends.</summary>
    private static async Task<PendingChange> QueueLinkDeletionAsync(TestDb t, Solution filedOn, Solution otherEnd)
    {
        var link = new ItemLink { FromType = "Solution", FromId = filedOn.Id, ToType = "Solution", ToId = otherEnd.Id, CreatedBy = "Eve" };
        t.Db.Links.Add(link);
        await t.Db.SaveChangesAsync();
        return await new TestServices(t.Db, Eve).Approvals.SubmitAsync(ApprovalService.LinkChangeType, "Delete",
            "Solution", filedOn.Id, filedOn.Title,
            new { LinkId = link.Id, link.FromType, link.FromId, link.ToType, link.ToId });
    }

    /// <summary>Delete the solution as the admin, the UI path.</summary>
    private static async Task DeleteAsync(TestDb t, Solution sol)
    {
        using var adminDb = t.As(Root);
        await new TestServices(adminDb, Root).Content.DeleteAsync("Solution", await adminDb.Solutions.SingleAsync(s => s.Id == sol.Id));
    }
}
