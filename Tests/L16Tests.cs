using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Tests;

/// <summary>L16: a mentor's own tick skips only the per-step notice to themselves. It still records
/// the step as notified and still runs the handover check, so ticking the last step sends the
/// handover notice and a later re-tick by the newcomer does not mail the mentor about the step.</summary>
public class L16Tests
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

    private static async Task<(TestRoadmap kit, RecordingEmail email, int first, int last)> ArrangeAsync(TestDb t)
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
        return (kit, email, s1.Id, s2.Id);
    }

    [Fact]
    public async Task Toggle_by_mentor_on_last_step_sends_handover_notice()
    {
        using var t = new TestDb(FakeUser.Viewer("Ned"));
        var (kit, email, first, last) = await ArrangeAsync(t);
        await kit.Roadmap.ToggleAsync("ned", first);

        await kit.Roadmap.ToggleAsync("ned", last, "mia");

        Assert.NotNull(t.Db.MentorAssignments.Single().HandoverEmailedAt);
        Assert.Single(email.Sent, s => s.Contains("ready for handover"));
        Assert.Single(t.Db.Notifications, n => n.Username == "mia" && n.Text.Contains("ready for handover"));
        Assert.DoesNotContain(email.Sent, s => s.Contains("Read the runbook"));
    }

    [Fact]
    public async Task Toggle_by_mentor_records_step_so_newcomer_retick_sends_no_mail()
    {
        using var t = new TestDb(FakeUser.Viewer("Ned"));
        var (kit, email, first, _) = await ArrangeAsync(t);

        await kit.Roadmap.ToggleAsync("ned", first, "mia");
        await kit.Roadmap.ToggleAsync("ned", first);
        await kit.Roadmap.ToggleAsync("ned", first);

        Assert.Contains(first.ToString(), t.Db.MentorAssignments.Single().NotifiedStepIds.Split(','));
        Assert.DoesNotContain(email.Sent, s => s.Contains("Get a laptop"));
        Assert.DoesNotContain(t.Db.Notifications, n => n.Username == "mia");
    }
}
