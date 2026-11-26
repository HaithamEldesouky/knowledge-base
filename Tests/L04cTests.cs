using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

/// <summary>L04c: a v1 PUT is a partial update — a field left out of the body keeps its stored value.</summary>
public class L04cTests
{
    private static HttpContext Writable()
    {
        var http = new DefaultHttpContext();
        http.Items["ApiWrite"] = true;
        return http;
    }

    private static async Task<Project> SeedProjectAsync(TestDb t)
    {
        var p = new Project { Name = "P", Summary = "Sum", Owner = "Team", Tags = "a,b", HowToUseHtml = "<p>How</p>", OwnerUsername = "N/A" };
        t.Db.Projects.Add(p);
        await t.Db.SaveChangesAsync();
        return p;
    }

    [Fact]
    public async Task PutSolution_keeps_tags_project_and_summary_left_out()
    {
        using var t = new TestDb(FakeUser.Admin("Boss"));
        var p = await SeedProjectAsync(t);
        var s = new Solution { Title = "S", Category = "C", Summary = "Sum", ContentHtml = "<p>Body</p>", Tags = "x,y", ProjectId = p.Id };
        t.Db.Solutions.Add(s);
        await t.Db.SaveChangesAsync();

        var result = await ApiV1Endpoints.PutSolutionAsync(s.Id, new SolutionInput("New title", "C", null, null, null, null, null),
            t.Db, new HtmlSanitizerService(), new RevisionService(t.Db), Writable(), default);

        Assert.Equal(200, ((IStatusCodeHttpResult)result).StatusCode);
        Assert.Equal("New title", s.Title);
        Assert.Equal("x,y", s.Tags);
        Assert.Equal(p.Id, s.ProjectId);
        Assert.Equal("Sum", s.Summary);
    }

    [Fact]
    public async Task PutSolution_project_id_zero_unlinks_the_project()
    {
        using var t = new TestDb(FakeUser.Admin("Boss"));
        var p = await SeedProjectAsync(t);
        var s = new Solution { Title = "S", Category = "C", Summary = "Sum", ContentHtml = "<p>Body</p>", ProjectId = p.Id };
        t.Db.Solutions.Add(s);
        await t.Db.SaveChangesAsync();

        var result = await ApiV1Endpoints.PutSolutionAsync(s.Id, new SolutionInput("S", "C", null, null, null, 0, null),
            t.Db, new HtmlSanitizerService(), new RevisionService(t.Db), Writable(), default);

        Assert.Equal(200, ((IStatusCodeHttpResult)result).StatusCode);
        Assert.Null(s.ProjectId);
    }

    [Fact]
    public async Task PutProject_keeps_summary_owner_and_tags_left_out()
    {
        using var t = new TestDb(FakeUser.Admin("Boss"));
        var p = await SeedProjectAsync(t);
        var video = new FeaturedVideoService(new FileStorageService(new TempEnv(), NullLogger<FileStorageService>.Instance));

        var result = await ApiV1Endpoints.PutProjectAsync(p.Id, new ProjectInput("Renamed", null, null, null, null, null, null),
            t.Db, new HtmlSanitizerService(), new RevisionService(t.Db), video, Writable(), default);

        Assert.Equal(200, ((IStatusCodeHttpResult)result).StatusCode);
        Assert.Equal("Renamed", p.Name);
        Assert.Equal("Sum", p.Summary);
        Assert.Equal("Team", p.Owner);
        Assert.Equal("a,b", p.Tags);
    }

    [Fact]
    public async Task PutScript_keeps_description_tags_and_links_left_out()
    {
        using var t = new TestDb(FakeUser.Admin("Boss"));
        var p = await SeedProjectAsync(t);
        var sol = new Solution { Title = "S", Category = "C" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        var sc = new Script { Title = "Sc", Language = "PowerShell", Code = "Get-Date", Description = "Desc", Tags = "t", SolutionId = sol.Id, ProjectId = p.Id };
        t.Db.Scripts.Add(sc);
        await t.Db.SaveChangesAsync();

        var result = await ApiV1Endpoints.PutScriptAsync(sc.Id, new ScriptInput("Sc2", null, "PowerShell", null!, null, null, null, null),
            t.Db, new RevisionService(t.Db), Writable(), default);

        Assert.Equal(200, ((IStatusCodeHttpResult)result).StatusCode);
        Assert.Equal("Sc2", sc.Title);
        Assert.Equal("Desc", sc.Description);
        Assert.Equal("t", sc.Tags);
        Assert.Equal(sol.Id, sc.SolutionId);
        Assert.Equal(p.Id, sc.ProjectId);
    }

    [Fact]
    public async Task PutTaskReport_keeps_summary_tags_and_project_left_out()
    {
        using var t = new TestDb(FakeUser.Admin("Boss"));
        var p = await SeedProjectAsync(t);
        var tr = new TaskReport { Title = "T", Category = "C", Summary = "Sum", ContentHtml = "<p>Body</p>", Tags = "t", ProjectId = p.Id, OwnerUsername = "N/A" };
        t.Db.TaskReports.Add(tr);
        await t.Db.SaveChangesAsync();

        var result = await ApiV1Endpoints.PutTaskReportAsync(tr.Id, new TaskReportInput("T2", "C", null, null, null, null, null),
            t.Db, new HtmlSanitizerService(), new RevisionService(t.Db), Writable(), default);

        Assert.Equal(200, ((IStatusCodeHttpResult)result).StatusCode);
        Assert.Equal("Sum", tr.Summary);
        Assert.Equal("t", tr.Tags);
        Assert.Equal(p.Id, tr.ProjectId);
    }

    [Fact]
    public async Task PutRequest_keeps_handling_template_summary_and_tags_left_out()
    {
        using var t = new TestDb(FakeUser.Admin("Boss"));
        var r = new Request { Title = "R", Category = "C", Handling = "Handled by L2", TemplateName = "Tpl", Summary = "Sum", Tags = "t" };
        t.Db.Requests.Add(r);
        await t.Db.SaveChangesAsync();

        var result = await ApiV1Endpoints.PutRequestAsync(r.Id, new RequestInput("R2", "C", null, null, null, null, null, null),
            t.Db, new HtmlSanitizerService(), new RevisionService(t.Db), Writable(), default);

        Assert.Equal(200, ((IStatusCodeHttpResult)result).StatusCode);
        Assert.Equal("Handled by L2", r.Handling);
        Assert.Equal("Tpl", r.TemplateName);
        Assert.Equal("Sum", r.Summary);
        Assert.Equal("t", r.Tags);
    }
}
