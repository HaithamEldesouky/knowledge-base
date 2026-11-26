using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages.GetStarted;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

/// <summary>The roadmap is one editable template plus, per newcomer, whatever their mentor changed
/// for them: a step rewritten, a step skipped, a step only they get. Tailoring one newcomer's copy
/// must never reach the template or anybody else's checklist.</summary>
public class RoadmapTailoringTests
{
    private static FakeUser Mentor(string name) => new()
    {
        Name = name, Username = name.ToLowerInvariant(), CanWrite = false, CanDelete = false, IsMentor = true
    };

    /// <summary>Mia mentors Ned and Nia. Two shared steps.</summary>
    private static async Task<(int first, int second)> ArrangeAsync(TestDb t)
    {
        t.Db.Users.AddRange(
            new AppUser { Username = "mia", DisplayName = "Mia Mentor", PasswordHash = "x", IsMentor = true },
            new AppUser { Username = "ned", DisplayName = "Ned Newcomer", PasswordHash = "x" },
            new AppUser { Username = "nia", DisplayName = "Nia Newcomer", PasswordHash = "x" });
        var a = new RoadmapItem { Title = "Get a laptop", SortOrder = 1 };
        var b = new RoadmapItem { Title = "Read the runbook", SortOrder = 2 };
        t.Db.RoadmapItems.AddRange(a, b);
        await t.Db.SaveChangesAsync();

        var admin = new TestRoadmap(t.Db, FakeUser.Admin("Admin")).Mentors;
        await admin.AssignAsync("ned", "mia");
        await admin.AssignAsync("nia", "mia");
        return (a.Id, b.Id);
    }

    [Fact]
    public async Task Everyone_starts_from_the_same_template()
    {
        var mia = Mentor("Mia");
        using var t = new TestDb(mia);
        var (first, second) = await ArrangeAsync(t);
        var kit = new TestRoadmap(t.Db, mia);

        var ned = await kit.Roadmap.GetItemsForAsync("ned");

        Assert.Equal(new[] { first, second }, ned.Select(i => i.Id));
    }

    [Fact]
    public async Task A_tailored_step_replaces_the_shared_one_for_that_newcomer_alone()
    {
        var mia = Mentor("Mia");
        using var t = new TestDb(mia);
        var (first, _) = await ArrangeAsync(t);
        var kit = new TestRoadmap(t.Db, mia);

        var own = await kit.Roadmap.TailorAsync(first, "ned");
        own.Title = "Collect the loaner laptop from Mia";
        await kit.Roadmap.SaveAsync(own);

        var ned = await kit.Roadmap.GetItemsForAsync("ned");
        var nia = await kit.Roadmap.GetItemsForAsync("nia");

        Assert.Equal("Collect the loaner laptop from Mia", ned.Single(i => i.Id == own.Id).Title);
        Assert.DoesNotContain(ned, i => i.Id == first);
        Assert.Equal(2, ned.Count);
        // Nia and the template are untouched.
        Assert.Contains(nia, i => i.Id == first && i.Title == "Get a laptop");
        Assert.Equal("Get a laptop", (await kit.Roadmap.GetItemsAsync()).Single(i => i.Id == first).Title);
    }

    [Fact]
    public async Task Tailoring_a_step_keeps_the_tick_the_newcomer_already_gave_it()
    {
        var mia = Mentor("Mia");
        using var t = new TestDb(mia);
        var (first, _) = await ArrangeAsync(t);
        var kit = new TestRoadmap(t.Db, mia);
        await kit.Roadmap.ToggleAsync("ned", first, "ned");

        var own = await kit.Roadmap.TailorAsync(first, "ned");

        Assert.Equal(new[] { own.Id }, (await kit.Roadmap.CompletedItemIdsAsync("ned")).ToArray());
        Assert.Equal((1, 2), await kit.Plan.CountsAsync("ned"));
    }

    [Fact]
    public async Task A_skipped_step_leaves_that_newcomers_checklist_and_their_total()
    {
        var mia = Mentor("Mia");
        using var t = new TestDb(mia);
        var (first, second) = await ArrangeAsync(t);
        var kit = new TestRoadmap(t.Db, mia);

        await kit.Roadmap.TailorAsync(first, "ned", hide: true);

        Assert.Equal(new[] { second }, (await kit.Roadmap.GetItemsForAsync("ned")).Select(i => i.Id));
        Assert.Equal((0, 1), await kit.Plan.CountsAsync("ned"));
        Assert.Equal((0, 2), await kit.Plan.CountsAsync("nia"));
    }

    [Fact]
    public async Task Skipping_and_restoring_a_step_they_already_have_their_own_copy_of()
    {
        var mia = Mentor("Mia");
        using var t = new TestDb(mia);
        var (first, second) = await ArrangeAsync(t);
        var kit = new TestRoadmap(t.Db, mia);
        var own = await kit.Roadmap.TailorAsync(first, "ned");

        await kit.Roadmap.TailorAsync(first, "ned", hide: true);
        Assert.Equal(new[] { second }, (await kit.Roadmap.GetItemsForAsync("ned")).Select(i => i.Id));

        await kit.Roadmap.TailorAsync(first, "ned", hide: false);
        Assert.Equal(new[] { own.Id, second }, (await kit.Roadmap.GetItemsForAsync("ned")).Select(i => i.Id));
        Assert.Single(await t.Db.RoadmapItems.Where(i => i.NewcomerUsername == "ned").ToListAsync());
    }

    [Fact]
    public async Task Resetting_puts_the_newcomer_back_on_the_shared_step_with_their_tick()
    {
        var mia = Mentor("Mia");
        using var t = new TestDb(mia);
        var (first, _) = await ArrangeAsync(t);
        var kit = new TestRoadmap(t.Db, mia);
        var own = await kit.Roadmap.TailorAsync(first, "ned");
        await kit.Roadmap.ToggleAsync("ned", own.Id, "mia");

        await kit.Roadmap.ResetToTemplateAsync(first, "ned");

        Assert.Contains(await kit.Roadmap.GetItemsForAsync("ned"), i => i.Id == first);
        Assert.Equal(new[] { first }, (await kit.Roadmap.CompletedItemIdsAsync("ned")).ToArray());
        Assert.False(await t.Db.RoadmapItems.AnyAsync(i => i.Id == own.Id));
    }

    [Fact]
    public async Task A_step_added_for_one_newcomer_is_only_on_their_checklist()
    {
        var mia = Mentor("Mia");
        using var t = new TestDb(mia);
        await ArrangeAsync(t);
        var kit = new TestRoadmap(t.Db, mia);

        var extra = new RoadmapItem { Title = "Shadow the on-call rota", SortOrder = 3, NewcomerUsername = "ned" };
        await kit.Roadmap.SaveAsync(extra);

        Assert.Contains(await kit.Roadmap.GetItemsForAsync("ned"), i => i.Id == extra.Id);
        Assert.DoesNotContain(await kit.Roadmap.GetItemsForAsync("nia"), i => i.Id == extra.Id);
        Assert.DoesNotContain(await kit.Roadmap.GetItemsAsync(), i => i.Id == extra.Id);
    }

    [Fact]
    public async Task Deleting_a_template_step_takes_every_tailored_copy_with_it()
    {
        var mia = Mentor("Mia");
        using var t = new TestDb(mia);
        var (first, second) = await ArrangeAsync(t);
        var kit = new TestRoadmap(t.Db, mia);
        await kit.Roadmap.TailorAsync(first, "ned");

        await kit.Roadmap.DeleteAsync(first);

        Assert.Equal(new[] { second }, (await kit.Roadmap.GetItemsForAsync("ned")).Select(i => i.Id));
        Assert.Single(await t.Db.RoadmapItems.ToListAsync());
    }

    [Fact]
    public async Task A_newcomers_own_step_is_not_reachable_from_someone_elses_roadmap()
    {
        var mia = Mentor("Mia");
        using var t = new TestDb(mia);
        await ArrangeAsync(t);
        var kit = new TestRoadmap(t.Db, mia);
        var extra = new RoadmapItem { Title = "Ned only", SortOrder = 9, NewcomerUsername = "ned" };
        await kit.Roadmap.SaveAsync(extra);

        var page = new StepModel(kit.Roadmap, mia, kit.Mentors) { Newcomer = "nia" };
        var result = await page.OnGetAsync(extra.Id);

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task A_mentor_cannot_tailor_a_newcomer_who_is_not_theirs()
    {
        var max = Mentor("Max");
        using var t = new TestDb(max);
        await ArrangeAsync(t);
        t.Db.Users.Add(new AppUser { Username = "max", DisplayName = "Max Mentor", PasswordHash = "x", IsMentor = true });
        await t.Db.SaveChangesAsync();

        var result = await NewManage(t, max, "ned").OnGetAsync(null);

        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal("/AccessDenied", redirect.PageName);
    }

    [Fact]
    public async Task Manage_without_a_newcomer_edits_the_shared_template()
    {
        var mia = Mentor("Mia");
        using var t = new TestDb(mia);
        var (first, second) = await ArrangeAsync(t);
        var page = NewManage(t, mia, null);

        await page.OnGetAsync(null);

        Assert.False(page.Tailoring);
        Assert.Equal(new[] { first, second }, page.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task Manage_for_a_newcomer_shows_their_copy_including_the_steps_they_skip()
    {
        var mia = Mentor("Mia");
        using var t = new TestDb(mia);
        var (first, _) = await ArrangeAsync(t);
        var kit = new TestRoadmap(t.Db, mia);
        await kit.Roadmap.TailorAsync(first, "ned", hide: true);

        var page = NewManage(t, mia, "ned");
        await page.OnGetAsync(null);

        Assert.True(page.Tailoring);
        Assert.Equal(2, page.Items.Count);
        Assert.Contains(page.Items, i => !i.IsActive && i.TemplateItemId == first);
    }

    private static ManageModel NewManage(TestDb t, IUserContext user, string? newcomer)
    {
        var kit = new TestRoadmap(t.Db, user);
        return new(kit.Roadmap, user, new ActivityService(t.Db, user, NullLogger<ActivityService>.Instance),
            new HtmlSanitizerService(), kit.Mentors, TestVideo.Service())
        { Newcomer = newcomer };
    }

    [Fact]
    public async Task A_tailored_copy_keeps_the_steps_featured_video()
    {
        var mia = Mentor("Mia");
        using var t = new TestDb(mia);
        var (first, _) = await ArrangeAsync(t);
        var template = await t.Db.RoadmapItems.FindAsync(first);
        template!.VideoUrl = "/media/intro.mp4";
        template.VideoCaptionsUrl = "/media/intro.vtt";
        template.VideoTranscript = "Welcome aboard";
        template.VideoDurationSeconds = 95;
        await t.Db.SaveChangesAsync();

        var own = await new TestRoadmap(t.Db, mia).Roadmap.TailorAsync(first, "ned");

        Assert.Equal("/media/intro.mp4", own.VideoUrl);
        Assert.Equal("/media/intro.vtt", own.VideoCaptionsUrl);
        Assert.Equal("Welcome aboard", own.VideoTranscript);
        Assert.Equal(95, own.VideoDurationSeconds);
    }
}
