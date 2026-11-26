using ITKnowledgeBase.Endpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Tests;

/// <summary>R04: v1 system-owner (Contact) writes are held to the same length limits as the form.</summary>
public class R04Tests
{
    [Fact]
    public void TooLong_rejects_over_length_service_name()
    {
        var input = new ContactInput(new string('x', 5007), null, "Owner", null, null);

        var result = ApiV1Endpoints.TooLong(input);

        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public void TooLong_accepts_contact_fields_at_the_limit()
    {
        var input = new ContactInput(new string('x', 200), new string('x', 200), new string('x', 300), new string('x', 80), new string('x', 500));

        Assert.Null(ApiV1Endpoints.TooLong(input));
    }
}
