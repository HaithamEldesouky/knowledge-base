using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

/// <summary>H03b: when someone else's submission supersedes a pending change, its author gets a
/// bell notification and a mail; replacing your own change tells nobody.</summary>
public class H03bTests
{
    /// <summary>Captures every mail instead of sending it.</summary>
    private sealed class RecordingEmail : EmailService
    {
        public List<(string Subject, string To)> Sent { get; } = new();
        public RecordingEmail(AppDbContext db) : base(db, new HttpContextAccessor(), NullLogger<EmailService>.Instance) { }

        public override Task<(bool ok, string? error)> SendAsync(string subject, string htmlBody, string? recipientsOverride = null)
        {
            Sent.Add((subject, recipientsOverride ?? ""));
            return Task.FromResult<(bool, string?)>((true, null));
        }
    }

    private static ApprovalService Approvals(AppDbContext db, IUserContext user, EmailService email)
        => new(db, user, new ActivityService(db, user, NullLogger<ActivityService>.Instance), email,
            new NotificationService(db), new LinkService(db),
            new FileStorageService(new TempEnv(), NullLogger<FileStorageService>.Instance), new NullServices());

    private sealed class NullServices : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    private static async Task<Solution> SeedAsync(TestDb t)
    {
        t.Db.Users.Add(new AppUser { Username = "eve", DisplayName = "Eve", PasswordHash = "x", Email = "eve@example.com" });
        var sol = new Solution { Title = "Live", Category = "Net", Summary = "as published" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        return sol;
    }

    [Fact]
    public async Task Submit_superseding_another_authors_change_notifies_that_author()
    {
        var eve = FakeUser.Editor("Eve");
        var bob = FakeUser.Editor("Bob");
        using var t = new TestDb(eve);
        var sol = await SeedAsync(t);
        var email = new RecordingEmail(t.Db);
        await Approvals(t.Db, eve, email).SubmitAsync("Solution", "Update", "Solution", sol.Id, "Live", new { Title = "Eve's" });
        email.Sent.Clear();

        await Approvals(t.Db, bob, email).SubmitAsync("Solution", "Update", "Solution", sol.Id, "Live", new { Title = "Bob's" });

        var bell = await t.Db.Notifications.SingleAsync(n => n.Username == "eve");
        Assert.Contains("Bob", bell.Text);
        Assert.Contains("replaced yours", bell.Text);
        Assert.Contains(email.Sent, m => m.To == "eve@example.com" && m.Subject.Contains("superseded"));
    }

    [Fact]
    public void AuthorLinkFor_superseded_new_item_goes_to_the_list_page_not_the_queue()
    {
        var link = ApprovalService.AuthorLinkFor(new PendingChange { TargetType = "Solution", TargetId = 0, Action = "Create" });

        Assert.Equal("/Solutions", link);
    }

    [Fact]
    public void AuthorLinkFor_unknown_target_type_goes_to_notifications()
    {
        var link = ApprovalService.AuthorLinkFor(new PendingChange { TargetType = "Widget", TargetId = 5 });

        Assert.Equal("/Notifications", link);
    }

    [Fact]
    public async Task Submit_replacing_own_change_notifies_nobody_of_a_supersede()
    {
        var eve = FakeUser.Editor("Eve");
        using var t = new TestDb(eve);
        var sol = await SeedAsync(t);
        var email = new RecordingEmail(t.Db);
        var approvals = Approvals(t.Db, eve, email);
        await approvals.SubmitAsync("Solution", "Update", "Solution", sol.Id, "Live", new { Title = "One" });

        await approvals.SubmitAsync("Solution", "Update", "Solution", sol.Id, "Live", new { Title = "Two" });

        Assert.False(await t.Db.Notifications.AnyAsync(n => n.Username == "eve"));
        Assert.DoesNotContain(email.Sent, m => m.Subject.Contains("superseded"));
    }
}
