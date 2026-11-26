using ITKnowledgeBase.Endpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Tests;

// A restore request that is not a form (e.g. a JSON body) is a 400, not a 500.
public class L06Tests
{
    [Fact]
    public async Task Restore_with_json_body_returns_bad_request()
    {
        var http = new DefaultHttpContext();
        http.Request.ContentType = "application/json";
        http.Request.Body = new MemoryStream("{}"u8.ToArray());

        var result = await ApiEndpoints.RestoreBackupAsync(http.Request, FakeUser.Admin("boss"), null!, null!, CancellationToken.None);

        Assert.Equal(400, ((IStatusCodeHttpResult)result).StatusCode);
    }
}
