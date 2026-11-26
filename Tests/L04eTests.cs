using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;
using Microsoft.AspNetCore.Http;

namespace Tests;

/// <summary>GET /api/v1/system-owners/{id}: one owner by id, 404 when missing.</summary>
public class L04eTests
{
    [Fact]
    public async Task GetSystemOwner_returns_the_contact()
    {
        using var t = new TestDb(FakeUser.Admin("Boss"));
        var c = new Contact { ServiceName = "VPN", Owners = "Ann" };
        t.Db.Contacts.Add(c);
        await t.Db.SaveChangesAsync();

        var result = await ApiV1Endpoints.GetSystemOwnerAsync(c.Id, t.Db, CancellationToken.None);

        Assert.IsAssignableFrom<IValueHttpResult>(result);
        Assert.Equal(200, ((IStatusCodeHttpResult)result).StatusCode);
    }

    [Fact]
    public async Task GetSystemOwner_unknown_id_is_404()
    {
        using var t = new TestDb(FakeUser.Admin("Boss"));

        var result = await ApiV1Endpoints.GetSystemOwnerAsync(999, t.Db, CancellationToken.None);

        Assert.Equal(404, ((IStatusCodeHttpResult)result).StatusCode);
    }
}
