using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages.GetStarted;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Tests;

public class MentorServiceTests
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

    private static (MentorService mentors, RoadmapService roadmap, RecordingEmail email) Wire(AppDbContext db, IUserContext user)
    {
        var email = new RecordingEmail(db);
        var kit = new TestRoadmap(db, user, email);
        return (kit.Mentors, kit.Roadmap, email);
    }

    // A mentor (with or without an address), a newcomer paired with them, and a two-step roadmap.
    private static async Task<(int step1, int step2)> ArrangeAsync(TestDb t, string? mentorEmail = "mia@example.com")
    {
        t.Db.Users.AddRange(
            new AppUser { Username = "mia", DisplayName = "Mia Mentor", PasswordHash = "x", IsMentor = true, Email = mentorEmail },
            new AppUser { Username = "ned", DisplayName = "Ned Newcomer", PasswordHash = "x" });
        var s1 = new RoadmapItem { Title = "Get a laptop", SortOrder = 1 };
        var s2 = new RoadmapItem { Title = "Read the runbook", SortOrder = 2 };
        t.Db.RoadmapItems.AddRange(s1, s2);
        await t.Db.SaveChangesAsync();
        await Wire(t.Db, FakeUser.Admin("Admin")).mentors.AssignAsync("ned", "mia");
        return (s1.Id, s2.Id);
    }

    [Fact]
    public async Task Toggle_tick_untick_retick_sends_one_step_email()
    {
        var ned = FakeUser.Viewer("Ned");
        using var t = new TestDb(ned);
        var (step1, _) = await ArrangeAsync(t);
        var (_, roadmap, email) = Wire(t.Db, ned);

        await roadmap.ToggleAsync("ned", step1);
        await roadmap.ToggleAsync("ned", step1);
        await roadmap.ToggleAsync("ned", step1);

        Assert.Single(email.Sent);
        Assert.Equal("mia@example.com", email.Sent[0].To);
        Assert.Contains("Get a laptop", email.Sent[0].Subject);
    }

    [Fact]
    public async Task Toggle_reaching_100_percent_twice_sends_one_handover_email()
    {
        var ned = FakeUser.Viewer("Ned");
        using var t = new TestDb(ned);
        var (step1, step2) = await ArrangeAsync(t);
        var (_, roadmap, email) = Wire(t.Db, ned);

        await roadmap.ToggleAsync("ned", step1);
        await roadmap.ToggleAsync("ned", step2);
        await roadmap.ToggleAsync("ned", step2);
        await roadmap.ToggleAsync("ned", step2);

        Assert.Single(email.Sent, m => m.Subject.Contains("ready for handover"));
        Assert.NotNull(t.Db.MentorAssignments.Single().HandoverEmailedAt);
    }

    [Fact]
    public async Task Toggle_mentor_without_email_gets_bell_but_no_mail()
    {
        var ned = FakeUser.Viewer("Ned");
        using var t = new TestDb(ned);
        var (step1, _) = await ArrangeAsync(t, mentorEmail: null);
        var (_, roadmap, email) = Wire(t.Db, ned);

        await roadmap.ToggleAsync("ned", step1);

        Assert.Empty(email.Sent);
        Assert.Single(t.Db.Notifications, n => n.Username == "mia");
    }

    [Fact]
    public async Task ConfirmHandover_by_mentor_at_100_percent_stamps_assignment()
    {
        var mia = FakeUser.Viewer("Mia");
        mia.IsMentor = true;
        using var t = new TestDb(mia);
        var (step1, step2) = await ArrangeAsync(t);
        var (mentors, roadmap, _) = Wire(t.Db, mia);
        await roadmap.ToggleAsync("ned", step1);
        await roadmap.ToggleAsync("ned", step2);

        var mentees = await mentors.MenteesAsync();
        await mentors.ConfirmHandoverAsync(mentees.Single().Assignment.Id);

        Assert.True(mentees.Single().AllDone);
        Assert.NotNull(t.Db.MentorAssignments.Single().HandoverConfirmedAt);
    }

    [Fact]
    public async Task Non_mentor_cannot_see_mentees_or_confirm_handover()
    {
        var eve = FakeUser.Editor("Eve");
        using var t = new TestDb(eve);
        var (step1, step2) = await ArrangeAsync(t);
        var (mentors, roadmap, _) = Wire(t.Db, eve);
        await roadmap.ToggleAsync("ned", step1);
        await roadmap.ToggleAsync("ned", step2);
        var id = t.Db.MentorAssignments.Single().Id;

        var page = await new MenteesModel(mentors).OnGetAsync();

        Assert.IsType<RedirectToPageResult>(page);
        await Assert.ThrowsAsync<InvalidOperationException>(() => mentors.MenteesAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => mentors.ConfirmHandoverAsync(id));
        Assert.Null(t.Db.MentorAssignments.Single().HandoverConfirmedAt);
    }

    [Fact]
    public async Task ConfirmHandover_by_another_mentor_is_refused()
    {
        var max = FakeUser.Viewer("Max");
        max.IsMentor = true;
        using var t = new TestDb(max);
        var (step1, step2) = await ArrangeAsync(t);
        var (mentors, roadmap, _) = Wire(t.Db, max);
        await roadmap.ToggleAsync("ned", step1);
        await roadmap.ToggleAsync("ned", step2);

        var mentees = await mentors.MenteesAsync();

        Assert.Empty(mentees);
        await Assert.ThrowsAsync<InvalidOperationException>(() => mentors.ConfirmHandoverAsync(t.Db.MentorAssignments.Single().Id));
    }
}
