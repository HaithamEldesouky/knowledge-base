using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;
using Microsoft.AspNetCore.Http;

namespace Tests;

/// <summary>R09: PUT /api/v1/system-owners/{id} is a partial update — a field left out of the body keeps its stored value.</summary>
public class R09Tests
{
    private static HttpContext Writable()
    {
        var http = new DefaultHttpContext();
        http.Items["ApiWrite"] = true;
        return http;
    }

    [Fact]
    public async Task PutSystemOwner_keeps_url_and_category_left_out()
    {
        using var t = new TestDb(FakeUser.Admin("Boss"));
        var c = new Contact { ServiceName = "DNS", Url = "https://dns.example", Owners = "IT Team", Category = "Infra", Notes = "old notes" };
        t.Db.Contacts.Add(c);
        await t.Db.SaveChangesAsync();

        var result = await ApiV1Endpoints.PutSystemOwnerAsync(c.Id, new ContactInput(null!, null, null!, null, "new notes"),
            t.Db, Writable(), default);

        Assert.Equal(200, ((IStatusCodeHttpResult)result).StatusCode);
        Assert.Equal("https://dns.example", c.Url);
        Assert.Equal("Infra", c.Category);
        Assert.Equal("new notes", c.Notes);
        Assert.Equal("DNS", c.ServiceName);
        Assert.Equal("IT Team", c.Owners);
    }
}
