using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages.GetStarted;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Tests;

/// <summary>Whose roadmap progress a user may see and tick. A newcomer owns theirs; their mentor and
/// an admin may follow and tick it for them; nobody else may reach it. A mentor or admin who is not a
/// newcomer has no checklist of their own — they pick whose to open.</summary>
public class NewcomerProgressTests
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

    private static FakeUser Mentor(string name) => new()
    {
        Name = name, Username = name.ToLowerInvariant(), CanWrite = false, CanDelete = false, IsMentor = true
    };

    private static (IndexModel page, RoadmapService roadmap, RecordingEmail email) Wire(TestDb t, IUserContext user)
    {
        var email = new RecordingEmail(t.Db);
        var kit = new TestRoadmap(t.Db, user, email);
        return (new IndexModel(kit.Roadmap, user, kit.Mentors), kit.Roadmap, email);
    }

    // Mia mentors Ned. Max mentors nobody. Eve is a plain editor. Two steps on the roadmap.
    private static async Task<(int step1, int step2)> ArrangeAsync(TestDb t)
    {
        t.Db.Users.AddRange(
            new AppUser { Username = "mia", DisplayName = "Mia Mentor", PasswordHash = "x", IsMentor = true, Email = "mia@example.com" },
            new AppUser { Username = "max", DisplayName = "Max Mentor", PasswordHash = "x", IsMentor = true },
            new AppUser { Username = "ned", DisplayName = "Ned Newcomer", PasswordHash = "x" });
        var s1 = new RoadmapItem { Title = "Get a laptop", SortOrder = 1 };
        var s2 = new RoadmapItem { Title = "Read the runbook", SortOrder = 2 };
        t.Db.RoadmapItems.AddRange(s1, s2);
        await t.Db.SaveChangesAsync();

        var admin = FakeUser.Admin("Admin");
        await new TestRoadmap(t.Db, admin, new RecordingEmail(t.Db)).Mentors.AssignAsync("ned", "mia");
        return (s1.Id, s2.Id);
    }

    [Fact]
    public async Task Newcomer_without_a_pick_sees_their_own_checklist()
    {
        var ned = FakeUser.Viewer("Ned");
        using var t = new TestDb(ned);
        var (step1, _) = await ArrangeAsync(t);
        var (page, roadmap, _) = Wire(t, ned);
        await roadmap.ToggleAsync("ned", step1);

        await page.OnGetAsync();

        Assert.Equal("ned", page.Target);
        Assert.True(page.IsSelf);
        Assert.Contains(step1, page.Done);
        Assert.Empty(page.Choices);
    }

    [Fact]
    public async Task Admin_without_a_pick_gets_the_picker_and_no_checklist()
    {
        var admin = FakeUser.Admin("Admin");
        using var t = new TestDb(admin);
        await ArrangeAsync(t);
        var (page, _, _) = Wire(t, admin);

        await page.OnGetAsync();

        Assert.Null(page.Target);
        Assert.Empty(page.Done);
        Assert.Equal("ned", Assert.Single(page.Choices).Assignment.NewcomerUsername);
    }

    [Fact]
    public async Task Mentor_opens_their_newcomers_checklist_by_name()
    {
        var mia = Mentor("Mia");
        using var t = new TestDb(mia);
        var (step1, _) = await ArrangeAsync(t);
        var (page, roadmap, _) = Wire(t, mia);
        await roadmap.ToggleAsync("ned", step1);
        page.Newcomer = "ned";

        await page.OnGetAsync();

        Assert.Equal("ned", page.Target);
        Assert.False(page.IsSelf);
        Assert.Equal("Ned Newcomer", page.TargetName);
        Assert.Contains(step1, page.Done);
    }

    [Fact]
    public async Task Mentor_cannot_open_a_newcomer_who_is_not_theirs()
    {
        var max = Mentor("Max");
        using var t = new TestDb(max);
        await ArrangeAsync(t);
        var (page, _, _) = Wire(t, max);
        page.Newcomer = "ned";

        var result = await page.OnGetAsync();

        Assert.Equal("/AccessDenied", Assert.IsType<RedirectToPageResult>(result).PageName);
        Assert.Null(page.Target);
    }

    [Fact]
    public async Task A_plain_user_cannot_open_someone_elses_checklist()
    {
        var eve = FakeUser.Editor("Eve");
        using var t = new TestDb(eve);
        var (step1, _) = await ArrangeAsync(t);
        var (page, _, _) = Wire(t, eve);
        page.Newcomer = "ned";

        var get = await page.OnGetAsync();
        var post = await page.OnPostToggleAsync(step1);

        Assert.Equal("/AccessDenied", Assert.IsType<RedirectToPageResult>(get).PageName);
        Assert.Equal("/AccessDenied", Assert.IsType<RedirectToPageResult>(post).PageName);
        Assert.False(await t.Db.RoadmapProgress.AnyAsync());
    }

    [Fact]
    public async Task Admin_may_open_any_newcomer()
    {
        var admin = FakeUser.Admin("Admin");
        using var t = new TestDb(admin);
        await ArrangeAsync(t);
        var (page, _, _) = Wire(t, admin);
        page.Newcomer = "ned";

        await page.OnGetAsync();

        Assert.Equal("ned", page.Target);
        Assert.Equal("Ned Newcomer", page.TargetName);
    }

    [Fact]
    public async Task Mentor_ticking_records_against_the_newcomer_not_themselves()
    {
        var mia = Mentor("Mia");
        using var t = new TestDb(mia);
        var (step1, _) = await ArrangeAsync(t);
        var (page, _, _) = Wire(t, mia);
        page.Newcomer = "ned";

        await page.OnPostToggleAsync(step1);

        var progress = Assert.Single(await t.Db.RoadmapProgress.ToListAsync());
        Assert.Equal("ned", progress.Username);
        Assert.Equal(step1, progress.RoadmapItemId);
    }

    [Fact]
    public async Task Mentor_ticking_does_not_notify_themselves()
    {
        var mia = Mentor("Mia");
        using var t = new TestDb(mia);
        var (step1, _) = await ArrangeAsync(t);
        var (page, _, email) = Wire(t, mia);
        page.Newcomer = "ned";

        await page.OnPostToggleAsync(step1);

        Assert.Empty(email.Sent);
        Assert.False(await t.Db.Notifications.AnyAsync());
    }

    [Fact]
    public async Task Admin_ticking_still_notifies_the_newcomers_mentor()
    {
        var admin = FakeUser.Admin("Admin");
        using var t = new TestDb(admin);
        var (step1, _) = await ArrangeAsync(t);
        var (page, _, email) = Wire(t, admin);
        page.Newcomer = "ned";

        await page.OnPostToggleAsync(step1);

        Assert.Single(email.Sent);
        Assert.Single(await t.Db.Notifications.Where(n => n.Username == "mia").ToListAsync());
    }

    [Fact]
    public async Task A_supervisor_who_picked_nobody_cannot_tick_anything()
    {
        var admin = FakeUser.Admin("Admin");
        using var t = new TestDb(admin);
        var (step1, _) = await ArrangeAsync(t);
        var (page, _, _) = Wire(t, admin);

        var result = await page.OnPostToggleAsync(step1);

        Assert.Equal("/AccessDenied", Assert.IsType<RedirectToPageResult>(result).PageName);
        Assert.False(await t.Db.RoadmapProgress.AnyAsync());
    }

    [Fact]
    public async Task A_mentor_who_is_also_a_newcomer_keeps_their_own_checklist()
    {
        var mia = Mentor("Mia");
        using var t = new TestDb(mia);
        await ArrangeAsync(t);
        // An admin pairs Mia herself with Max, so she is a newcomer as well as a mentor.
        await new TestRoadmap(t.Db, FakeUser.Admin("Admin"), new RecordingEmail(t.Db)).Mentors.AssignAsync("mia", "max");
        var (page, _, _) = Wire(t, mia);

        await page.OnGetAsync();

        Assert.Equal("mia", page.Target);
        Assert.True(page.IsSelf);
    }
}
