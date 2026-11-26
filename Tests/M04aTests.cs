using System.Net;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Tests;

/// <summary>The public API rate limiter buckets unknown keys by client IP, valid keys by key.</summary>
public class M04aTests
{
    private static HttpContext Request(TestDb t, string? key, string ip)
    {
        var sp = new ServiceCollection().AddSingleton(t.Db).BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = sp };
        http.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        if (key is not null) http.Request.Headers["X-Api-Key"] = key;
        return http;
    }

    [Fact]
    public void ApiRatePartition_shares_one_bucket_for_unknown_keys_from_one_ip()
    {
        using var t = new TestDb(FakeUser.Admin("a"));

        var a = ServiceRegistration.ApiRatePartition(Request(t, "guess-1", "10.0.0.1"));
        var b = ServiceRegistration.ApiRatePartition(Request(t, "guess-2", "10.0.0.1"));
        var other = ServiceRegistration.ApiRatePartition(Request(t, "guess-1", "10.0.0.2"));

        Assert.Equal(a, b);
        Assert.NotEqual(a, other);
    }

    [Fact]
    public void ApiRatePartition_buckets_a_valid_key_by_key_and_a_revoked_one_by_ip()
    {
        using var t = new TestDb(FakeUser.Admin("a"));
        t.Db.ApiKeys.Add(new ApiKey { Name = "ok", KeyHash = ApiKey.Hash("good") });
        t.Db.ApiKeys.Add(new ApiKey { Name = "old", KeyHash = ApiKey.Hash("dead"), Revoked = true });
        t.Db.SaveChanges();

        var good1 = ServiceRegistration.ApiRatePartition(Request(t, "good", "10.0.0.1"));
        var good2 = ServiceRegistration.ApiRatePartition(Request(t, "good", "10.0.0.2"));
        var ip = ServiceRegistration.ApiRatePartition(Request(t, null, "10.0.0.1"));
        var dead = ServiceRegistration.ApiRatePartition(Request(t, "dead", "10.0.0.1"));

        Assert.Equal(good1, good2);
        Assert.NotEqual(good1, ip);
        Assert.Equal(ip, dead);
    }
}
