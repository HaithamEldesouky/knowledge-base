using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages.GetStarted;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>R13: on a shared template step viewed in a specific newcomer's context, Step offers
/// "Customise for this newcomer" instead of an Edit link that 404s on save (Manage's ownership
/// check rejects a template id posted while tailoring). Customising clones the step for that
/// newcomer and hands the caller off to edit the new copy.</summary>
public class R13Tests
{
    private static async Task<(TestDb t, RoadmapItem step)> SeedAsync(FakeUser viewer)
    {
        var t = new TestDb(viewer);
        t.Db.Users.Add(new AppUser { Username = "ned", DisplayName = "Ned Newcomer", PasswordHash = "x" });
        var step = new RoadmapItem { Title = "Set up VPN", SortOrder = 10, DueOffsetDays = 5, IsActive = true };
        t.Db.RoadmapItems.Add(step);
        await t.Db.SaveChangesAsync();
        return (t, step);
    }

    private static StepModel NewStep(TestDb t, IUserContext user)
    {
        var kit = new TestRoadmap(t.Db, user);
        return new(kit.Roadmap, user, kit.Mentors);
    }

    [Fact]
    public async Task Template_step_in_a_newcomers_view_offers_customise_not_edit()
    {
        var admin = FakeUser.Admin("Ann");
        var (t, step) = await SeedAsync(admin);
        var model = NewStep(t, admin);
        model.Newcomer = "ned";

        await model.OnGetAsync(step.Id);

        Assert.True(model.ShowCustomise);
    }

    [Fact]
    public async Task Template_step_at_large_keeps_normal_edit()
    {
        var admin = FakeUser.Admin("Ann");
        var (t, step) = await SeedAsync(admin);
        var model = NewStep(t, admin);
        // No ?newcomer= — admin isn't tracking anyone specific, so Target resolves to null.

        await model.OnGetAsync(step.Id);

        Assert.False(model.ShowCustomise);
    }

    [Fact]
    public async Task Customise_clones_the_step_for_that_newcomer_and_sends_to_edit_the_copy()
    {
        var admin = FakeUser.Admin("Ann");
        var (t, step) = await SeedAsync(admin);
        var model = NewStep(t, admin);
        model.Newcomer = "ned";

        var result = await model.OnPostCustomiseAsync(step.Id);

        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal("Manage", redirect.PageName);
        var own = await t.Db.RoadmapItems.SingleAsync(i => i.NewcomerUsername == "ned");
        Assert.Equal(step.Id, own.TemplateItemId);
        Assert.Equal(own.Id, redirect.RouteValues!["edit"]);
        Assert.Equal("ned", redirect.RouteValues!["newcomer"]);
    }
}
