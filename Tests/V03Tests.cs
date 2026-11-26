using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Tests;

/// <summary>V03: deleting an item closes everything queued against it with one mail per author,
/// however many of their changes were closed — a mail per change made the delete itself grow by a
/// synchronous send per pending change. The bells are untouched: one per change, worded as a
/// closure (a rejection before #340), read from the #328 presenter.</summary>
public class V03Tests
{
    /// <summary>Captures every mail instead of sending it.</summary>
    private sealed class RecordingEmail : EmailService
    {
        public List<(string Subject, string Body, string? To)> Sent { get; } = new();
        public RecordingEmail(AppDbContext db) : base(db, new HttpContextAccessor(), NullLogger<EmailService>.Instance) { }

        /// <summary>The mails a closing delete sent — the submission notices are not these.</summary>
        public List<(string Subject, string Body, string? To)> Closings
            => Sent.Where(m => m.Subject.Contains("closed —")).ToList();

        public override Task<(bool ok, string? error)> SendAsync(string subject, string htmlBody, string? recipientsOverride = null)
        {
            Sent.Add((subject, htmlBody, recipientsOverride));
            return Task.FromResult<(bool, string?)>((true, null));
        }
    }

    /// <summary>The write pipeline of <see cref="TestServices"/>, with the mail captured.</summary>
    private sealed class Kit
    {
        public ContentService Content { get; }
        public ApprovalService Approvals { get; }
        public RecordingEmail Email { get; }

        public Kit(AppDbContext db, IUserContext user)
        {
            var storage = new FileStorageService(new TempEnv(), NullLogger<FileStorageService>.Instance);
            var activity = new ActivityService(db, user, NullLogger<ActivityService>.Instance);
            Email = new RecordingEmail(db);
            Approvals = new ApprovalService(db, user, activity, Email, new NotificationService(db),
                new LinkService(db), storage, new Resolver(() => Content!));
            Content = new ContentService(db, storage, new RevisionService(db), user, activity, Email, Approvals);
        }

        private sealed class Resolver : IServiceProvider
        {
            private readonly Func<ContentService> _content;
            public Resolver(Func<ContentService> content) => _content = content;
            public object? GetService(Type serviceType) =>
                serviceType == typeof(ContentService) ? _content()
                : serviceType == typeof(HtmlSanitizerService) ? new HtmlSanitizerService() : null;
        }
    }

    private static readonly FakeUser Eve = FakeUser.Editor("Eve");
    private static readonly FakeUser Otto = FakeUser.Editor("Otto");
    private static readonly FakeUser Root = FakeUser.Admin("Root");

    [Fact]
    public async Task Delete_sends_one_mail_for_four_changes_by_the_same_author()
    {
        using var t = new TestDb(Eve);
        var sol = await ArrangeAsync(t, "Runbook X");
        var mine = new Kit(t.Db, Eve);
        await mine.Content.UpdateAsync("Solution", sol, s => s.Summary = "mine", null);
        await QueueNoteAsync(mine.Approvals, sol);
        await QueueUploadAsync(mine.Approvals, sol);
        await QueueLinkAsync(mine.Approvals, sol, sol);

        var closer = await DeleteAsync(t, sol.Id);

        Assert.Equal(4, await t.As(Root).PendingChanges.CountAsync(c => c.Status == PendingStatus.Rejected));
        var mail = Assert.Single(closer.Email.Closings);
        Assert.Equal("eve@example.com", mail.To);
        Assert.Equal("Changes closed — Runbook X", mail.Subject);
        Assert.Contains("solution edit “Runbook X”", mail.Body);
        Assert.Contains("new note on “Runbook X”", mail.Body);
        Assert.Contains("new attachment “notes.txt” on “Runbook X”", mail.Body);
        Assert.Contains("new link between", mail.Body);
        Assert.Equal(4, await t.As(Root).Notifications.CountAsync(n => n.Username == "eve"));
    }

    [Fact]
    public async Task Delete_with_one_pending_change_sends_one_mail_and_the_usual_bell()
    {
        using var t = new TestDb(Eve);
        var sol = await ArrangeAsync(t, "Runbook X");
        await QueueNoteAsync(new Kit(t.Db, Eve).Approvals, sol);

        var closer = await DeleteAsync(t, sol.Id);

        var mail = Assert.Single(closer.Email.Closings);
        Assert.Equal("Change closed — Runbook X", mail.Subject);
        var bell = await t.As(Root).Notifications.SingleAsync(n => n.Username == "eve");
        Assert.Equal("Root closed your new note on “Runbook X” — item deleted", bell.Text);
    }

    [Fact]
    public async Task Delete_with_nothing_pending_sends_no_mail_at_all()
    {
        using var t = new TestDb(Eve);
        var sol = await ArrangeAsync(t, "Runbook X");

        var closer = await DeleteAsync(t, sol.Id);

        Assert.Empty(closer.Email.Closings);
        Assert.Empty(t.As(Root).Notifications);
    }

    [Fact]
    public async Task Delete_sends_one_mail_per_author_carrying_only_their_own_changes()
    {
        using var t = new TestDb(Eve);
        var sol = await ArrangeAsync(t, "Runbook X");
        await QueueNoteAsync(new Kit(t.Db, Eve).Approvals, sol, "Eve's note");
        using var ottoDb = t.As(Otto);
        await QueueNoteAsync(new Kit(ottoDb, Otto).Approvals, sol, "Otto's note");
        await QueueUploadAsync(new Kit(ottoDb, Otto).Approvals, sol);

        var closer = await DeleteAsync(t, sol.Id);

        Assert.Equal(2, closer.Email.Closings.Count);
        var toEve = Assert.Single(closer.Email.Closings, m => m.To == "eve@example.com");
        var toOtto = Assert.Single(closer.Email.Closings, m => m.To == "otto@example.com");
        Assert.Equal("Change closed — Runbook X", toEve.Subject);
        Assert.Equal("Changes closed — Runbook X", toOtto.Subject);
        Assert.DoesNotContain("attachment", toEve.Body);
        Assert.Contains("new attachment “notes.txt” on “Runbook X”", toOtto.Body);
    }

    [Fact]
    public async Task Delete_lists_a_link_filed_on_another_card_in_its_authors_mail()
    {
        using var t = new TestDb(Eve);
        var kept = await ArrangeAsync(t, "Solution Y");
        var doomed = await SeedSolutionAsync(t, "Solution X");
        // Filed on the surviving card, but pointing at the one about to go.
        await QueueLinkAsync(new Kit(t.Db, Eve).Approvals, kept, doomed);

        var closer = await DeleteAsync(t, doomed.Id);

        var mail = Assert.Single(closer.Email.Closings);
        Assert.Equal("Change closed — Solution X", mail.Subject);
        Assert.Contains("the linked item “Solution X” was deleted", mail.Body);
        Assert.Contains("Solution “Solution Y”", mail.Body);
    }

    [Fact]
    public async Task A_v1_api_delete_names_its_key_in_the_one_mail_it_sends()
    {
        using var t = new TestDb(Eve);
        var sol = await ArrangeAsync(t, "Runbook X");
        var mine = new Kit(t.Db, Eve);
        await QueueNoteAsync(mine.Approvals, sol);
        await QueueUploadAsync(mine.Approvals, sol);

        // What ApiV1Endpoints does after removing the row: close the queue in the key's name.
        using var adminDb = t.As(Root);
        var closer = new Kit(adminDb, Root);
        adminDb.Solutions.Remove(await adminDb.Solutions.SingleAsync(s => s.Id == sol.Id));
        await adminDb.SaveChangesAsync();
        await closer.Approvals.CloseForDeletedItemAsync("Solution", sol.Id, "API: ops key", "Runbook X");

        var mail = Assert.Single(closer.Email.Closings);
        Assert.Contains("API: ops key", mail.Body);
        Assert.Equal(2, await t.As(Root).Notifications.CountAsync(n => n.Username == "eve"));
        Assert.All(await t.As(Root).Notifications.ToListAsync(),
            n => Assert.StartsWith("API: ops key closed your ", n.Text));
    }

    /// <summary>A solution plus the two authors, each with an address to mail.</summary>
    private static async Task<Solution> ArrangeAsync(TestDb t, string title)
    {
        t.Db.Users.AddRange(
            new AppUser { Username = "eve", DisplayName = "Eve", PasswordHash = "x", Email = "eve@example.com" },
            new AppUser { Username = "otto", DisplayName = "Otto", PasswordHash = "x", Email = "otto@example.com" });
        await t.Db.SaveChangesAsync();
        return await SeedSolutionAsync(t, title);
    }

    private static async Task<Solution> SeedSolutionAsync(TestDb t, string title)
    {
        var sol = new Solution { Title = title, Category = "Net", Summary = "s", ContentHtml = "<p>body</p>" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        return sol;
    }

    /// <summary>Delete the solution as the admin — the UI path — and hand back the kit that did it,
    /// so the test can read the mail it sent.</summary>
    private static async Task<Kit> DeleteAsync(TestDb t, int solutionId)
    {
        using var adminDb = t.As(Root);
        var kit = new Kit(adminDb, Root);
        await kit.Content.DeleteAsync("Solution", await adminDb.Solutions.SingleAsync(s => s.Id == solutionId));
        return kit;
    }

    private static Task QueueNoteAsync(ApprovalService approvals, Solution sol, string body = "a note")
        => approvals.SubmitAsync(ApprovalService.CommentChangeType, "Create", "Solution", sol.Id, sol.Title,
            new { Body = body });

    private static Task QueueUploadAsync(ApprovalService approvals, Solution sol)
        => approvals.SubmitAsync(ApprovalService.AttachmentChangeType, "Create", "Solution", sol.Id, sol.Title,
            new { Files = new[] { new { FileName = "notes.txt", Url = "/media/x.txt", SizeBytes = 13L } } });

    private static Task QueueLinkAsync(ApprovalService approvals, Solution filedOn, Solution otherEnd)
        => approvals.SubmitAsync(ApprovalService.LinkChangeType, "Create", "Solution", filedOn.Id, filedOn.Title,
            new { FromType = "Solution", FromId = otherEnd.Id, ToType = "Solution", ToId = filedOn.Id });
}
