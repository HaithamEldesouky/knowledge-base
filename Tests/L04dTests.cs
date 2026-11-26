using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;
using Microsoft.AspNetCore.Http;

namespace Tests;

/// <summary>GET /api/v1/solutions/{id} carries ProjectId and IsPublished.</summary>
public class L04dTests
{
    [Fact]
    public async Task GetSolution_returns_project_id_and_is_published()
    {
        using var t = new TestDb(FakeUser.Admin("Boss"));
        var p = new Project { Name = "P" };
        t.Db.Projects.Add(p);
        await t.Db.SaveChangesAsync();
        var s = new Solution { Title = "S", Category = "C", ProjectId = p.Id, IsPublished = true };
        t.Db.Solutions.Add(s);
        await t.Db.SaveChangesAsync();

        var result = await ApiV1Endpoints.GetSolutionAsync(s.Id, t.Db, CancellationToken.None);

        var body = ((IValueHttpResult)result).Value!;
        Assert.Equal(p.Id, (int?)body.GetType().GetProperty("ProjectId")!.GetValue(body));
        Assert.Equal(true, body.GetType().GetProperty("IsPublished")!.GetValue(body));
    }
}
