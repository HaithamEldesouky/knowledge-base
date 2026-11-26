using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages.GetStarted;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

// Newcomer Manage saves only the form's fields: which roadmap a step belongs to is never taken from the post.
public class L19Tests
{
    [Fact]
    public async Task Save_new_step_ignores_posted_template_and_newcomer()
    {
        var admin = FakeUser.Admin("Boss");
        using var t = new TestDb(admin);
        var template = new RoadmapItem { Title = "Get a laptop", SortOrder = 1 };
        t.Db.RoadmapItems.Add(template);
        await t.Db.SaveChangesAsync();
        var page = NewManage(t, admin);
        page.Input = new RoadmapItem
        {
            Title = "Injected", DueOffsetDays = 5, IsActive = true,
            TemplateItemId = template.Id, NewcomerUsername = "ned", Url = "https://evil.example"
        };

        await page.OnPostSaveAsync();

        var saved = await t.Db.RoadmapItems.AsNoTracking().SingleAsync(i => i.Title == "Injected");
        Assert.Null(saved.TemplateItemId);
        Assert.Null(saved.NewcomerUsername);
        Assert.Null(saved.Url);
    }

    [Fact]
    public async Task Save_existing_step_keeps_its_template_link()
    {
        var admin = FakeUser.Admin("Boss");
        using var t = new TestDb(admin);
        var step = new RoadmapItem { Title = "Read the runbook", SortOrder = 1, DueOffsetDays = 3 };
        t.Db.RoadmapItems.Add(step);
        await t.Db.SaveChangesAsync();
        var page = NewManage(t, admin);
        page.Input = new RoadmapItem
        {
            Id = step.Id, Title = "Read the runbook twice", DueOffsetDays = 4, IsActive = true,
            TemplateItemId = 999, NewcomerUsername = "ned"
        };

        await page.OnPostSaveAsync();

        var saved = await t.Db.RoadmapItems.AsNoTracking().SingleAsync(i => i.Id == step.Id);
        Assert.Equal("Read the runbook twice", saved.Title);
        Assert.Null(saved.TemplateItemId);
        Assert.Null(saved.NewcomerUsername);
    }

    private static ManageModel NewManage(TestDb t, IUserContext user)
    {
        var kit = new TestRoadmap(t.Db, user);
        var http = new DefaultHttpContext();
        return new ManageModel(kit.Roadmap, user, new ActivityService(t.Db, user, NullLogger<ActivityService>.Instance),
            new HtmlSanitizerService(), kit.Mentors, TestVideo.Service())
        {
            PageContext = new PageContext(new ActionContext(http, new RouteData(), new PageActionDescriptor())),
            TempData = new TempDataDictionary(http, new NoTempDataStore())
        };
    }

    private sealed class NoTempDataStore : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }
}
