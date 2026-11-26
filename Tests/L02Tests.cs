using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;
using Microsoft.AspNetCore.Http;

namespace Tests;

/// <summary>
/// L02: a v1 write naming a ProjectId that does not exist must answer 400, not fail the save
/// on its foreign key as a 500. Solutions, scripts and task reports share the one check.
/// </summary>
public class L02Tests
{
    [Fact]
    public async Task UnknownProjectAsync_answers_400_for_a_missing_project()
    {
        using var t = new TestDb(FakeUser.Admin("Admin"));

        var result = await ApiV1Endpoints.UnknownProjectAsync(t.Db, 999, CancellationToken.None);

        var status = Assert.IsAssignableFrom<IStatusCodeHttpResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, status.StatusCode);
    }

    [Fact]
    public async Task UnknownProjectAsync_passes_an_existing_project_draft_or_none()
    {
        using var t = new TestDb(FakeUser.Admin("Admin"));
        var project = new Project { Name = "Portal", IsPublished = false };
        t.Db.Projects.Add(project);
        await t.Db.SaveChangesAsync();

        var existing = await ApiV1Endpoints.UnknownProjectAsync(t.Db, project.Id, CancellationToken.None);
        var none = await ApiV1Endpoints.UnknownProjectAsync(t.Db, null, CancellationToken.None);

        Assert.Null(existing);
        Assert.Null(none);
    }

    [Fact]
    public async Task UnknownSolutionAsync_answers_400_for_a_missing_solution()
    {
        using var t = new TestDb(FakeUser.Admin("Admin"));

        var result = await ApiV1Endpoints.UnknownSolutionAsync(t.Db, 999, CancellationToken.None);

        var status = Assert.IsAssignableFrom<IStatusCodeHttpResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, status.StatusCode);
    }

    [Fact]
    public async Task UnknownSolutionAsync_passes_an_existing_solution_draft_or_none()
    {
        using var t = new TestDb(FakeUser.Admin("Admin"));
        var solution = new Solution { Title = "Fix", IsPublished = false };
        t.Db.Solutions.Add(solution);
        await t.Db.SaveChangesAsync();

        var existing = await ApiV1Endpoints.UnknownSolutionAsync(t.Db, solution.Id, CancellationToken.None);
        var none = await ApiV1Endpoints.UnknownSolutionAsync(t.Db, null, CancellationToken.None);

        Assert.Null(existing);
        Assert.Null(none);
    }
}
