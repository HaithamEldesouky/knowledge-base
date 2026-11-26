using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>
/// Uploading several files at once. The interesting case is a non-admin's upload: the
/// approval queue keeps one pending change per item, so a selection has to travel as one
/// change carrying every file — a change per file would leave only the last one queued.
/// </summary>
public class MultiAttachmentTests
{
    private static async Task<Solution> SeedSolutionAsync(TestDb t)
    {
        var sol = new Solution { Title = "Live", Category = "Net", Summary = "as published" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        return sol;
    }

    private static object Payload(params string[] names) => new
    {
        Files = names.Select(n => new
        {
            FileName = n,
            Url = "/media/" + n,
            SizeBytes = 10L,
            ContentType = "text/plain",
            TextContent = "body of " + n
        }).ToList()
    };

    [Fact]
    public async Task One_submission_of_three_files_stays_one_pending_change()
    {
        var editor = FakeUser.Editor("Eve");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t);
        var approvals = new TestServices(t.Db, editor).Approvals;

        await approvals.SubmitAsync("Attachment", "Create", "Solution", sol.Id,
            "a.txt and 2 more", Payload("a.txt", "b.txt", "c.txt"));

        var pending = await approvals.PendingAsync();
        Assert.Single(pending);
        Assert.Equal("a.txt and 2 more", pending[0].Title);
    }

    [Fact]
    public async Task Approving_that_change_attaches_every_file()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t);

        await new TestServices(t.Db, editor).Approvals.SubmitAsync("Attachment", "Create", "Solution",
            sol.Id, "a.txt and 2 more", Payload("a.txt", "b.txt", "c.txt"));

        using var adminDb = t.As(admin);
        var queue = new TestServices(adminDb, admin).Approvals;
        var pending = await queue.PendingAsync();
        var (ok, error) = await queue.ApproveAsync(pending[0].Id);
        Assert.True(ok, error);

        var files = await t.As(admin).Attachments
            .Where(a => a.OwnerType == "Solution" && a.OwnerId == sol.Id)
            .OrderBy(a => a.FileName).ToListAsync();

        Assert.Equal(new[] { "a.txt", "b.txt", "c.txt" }, files.Select(f => f.FileName));
        // The author of the upload is credited, not the admin who approved it.
        Assert.All(files, f => Assert.Equal("Eve", f.UploadedBy));
        // Extracted text travels with each file, so search still finds inside them.
        Assert.Contains(files, f => f.TextContent == "body of b.txt");
    }

    [Fact]
    public async Task A_change_queued_before_multi_upload_still_applies()
    {
        // A pending change written by the old single-file shape carries the fields flat.
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t);

        await new TestServices(t.Db, editor).Approvals.SubmitAsync("Attachment", "Create", "Solution",
            sol.Id, "notes.txt",
            new { FileName = "notes.txt", Url = "/media/notes.txt", SizeBytes = 12L, ContentType = "text/plain", TextContent = "hello" });

        using var adminDb = t.As(admin);
        var queue = new TestServices(adminDb, admin).Approvals;
        var pending = await queue.PendingAsync();
        var (ok, error) = await queue.ApproveAsync(pending[0].Id);

        Assert.True(ok, error);
        var att = await t.As(admin).Attachments.SingleAsync();
        Assert.Equal("notes.txt", att.FileName);
        Assert.Equal("hello", att.TextContent);
    }

    [Fact]
    public async Task An_admins_upload_of_several_files_needs_no_approval_at_all()
    {
        // Admins write directly, so the queue is not involved and every file lands at once.
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(admin);
        var sol = await SeedSolutionAsync(t);

        t.Db.Attachments.AddRange(
            new Attachment { OwnerType = "Solution", OwnerId = sol.Id, FileName = "one.pdf", Url = "/media/one.pdf", UploadedBy = "Root" },
            new Attachment { OwnerType = "Solution", OwnerId = sol.Id, FileName = "two.pdf", Url = "/media/two.pdf", UploadedBy = "Root" });
        await t.Db.SaveChangesAsync();

        Assert.Empty(await new TestServices(t.Db, admin).Approvals.PendingAsync());
        Assert.Equal(2, await t.Db.Attachments.CountAsync());
    }
}
