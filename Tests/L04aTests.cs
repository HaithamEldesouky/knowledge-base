using ITKnowledgeBase.Endpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Tests;

/// <summary>L04a: v1 API write bodies are held to the same length limits as the forms.</summary>
public class L04aTests
{
    [Fact]
    public void TooLong_rejects_5000_char_title_with_400()
    {
        var input = new SolutionInput(new string('x', 5000), "Cat", "Sum", null, null, null, null);

        var result = ApiV1Endpoints.TooLong(input);

        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public void TooLong_rejects_over_length_project_summary()
    {
        var input = new ProjectInput("Name", new string('x', 401), null, null, null, null, null);

        Assert.NotNull(ApiV1Endpoints.TooLong(input));
    }

    [Fact]
    public void TooLong_accepts_fields_at_the_limit()
    {
        var input = new SolutionInput(new string('x', 200), "Cat", new string('x', 400), null, null, null, null);

        Assert.Null(ApiV1Endpoints.TooLong(input));
    }
}
