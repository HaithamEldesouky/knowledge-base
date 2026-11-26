using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Tests;

/// <summary>L15: a mentor hears about a step once, even after the step is tailored for the
/// newcomer — the tailored copy has a new id but is the same step.</summary>
public class L15Tests
{
    /// <summary>Captures every mail instead of sending it.</summary>
    private sealed class RecordingEmail : EmailService
    {
        public List<string> Sent { get; } = new();
        public RecordingEmail(AppDbContext db) : base(db, new HttpContextAccessor(), NullLogger<EmailService>.Instance) { }

        public override Task<(bool ok, string? error)> SendAsync(string subject, string htmlBody, string? recipientsOverride = null)
        {
            Sent.Add(subject);
            return Task.FromResult<(bool, string?)>((true, null));
        }
    }

    private static async Task<(TestRoadmap kit, RecordingEmail email, int step)> ArrangeAsync(TestDb t)
    {
        t.Db.Users.AddRange(
            new AppUser { Username = "mia", DisplayName = "Mia Mentor", PasswordHash = "x", IsMentor = true, Email = "mia@example.com" },
            new AppUser { Username = "ned", DisplayName = "Ned Newcomer", PasswordHash = "x" });
        var s1 = new RoadmapItem { Title = "Get a laptop", SortOrder = 1 };
        var s2 = new RoadmapItem { Title = "Read the runbook", SortOrder = 2 };
        t.Db.RoadmapItems.AddRange(s1, s2);
        await t.Db.SaveChangesAsync();
        var email = new RecordingEmail(t.Db);
        var kit = new TestRoadmap(t.Db, FakeUser.Admin("Admin"), email);
        await kit.Mentors.AssignAsync("ned", "mia");
        return (kit, email, s1.Id);
    }

    private static int StepMails(RecordingEmail email) => email.Sent.Count(s => s.Contains("Get a laptop"));

    [Fact]
    public async Task Toggle_after_tailoring_a_notified_step_sends_no_second_mail()
    {
        using var t = new TestDb(FakeUser.Viewer("Ned"));
        var (kit, email, step) = await ArrangeAsync(t);
        await kit.Roadmap.ToggleAsync("ned", step);

        var copy = await kit.Roadmap.TailorAsync(step, "ned");
        await kit.Roadmap.ToggleAsync("ned", copy.Id);
        await kit.Roadmap.ToggleAsync("ned", copy.Id);

        Assert.Equal(1, StepMails(email));
        Assert.Single(t.Db.Notifications, n => n.Username == "mia" && n.Text.Contains("Get a laptop"));
    }

    [Fact]
    public async Task Toggle_after_resetting_a_notified_tailored_step_sends_no_second_mail()
    {
        using var t = new TestDb(FakeUser.Viewer("Ned"));
        var (kit, email, step) = await ArrangeAsync(t);
        var copy = await kit.Roadmap.TailorAsync(step, "ned");
        await kit.Roadmap.ToggleAsync("ned", copy.Id);

        await kit.Roadmap.ResetToTemplateAsync(step, "ned");
        await kit.Roadmap.ToggleAsync("ned", step);
        await kit.Roadmap.ToggleAsync("ned", step);

        Assert.Equal(1, StepMails(email));
    }
}
