using System.Net;
using System.Security.Cryptography;
using System.Text;
using ITKnowledgeBase.Services;
using Microsoft.Extensions.Configuration;

namespace Tests;

/// <summary>Reading releases from the private repository with a pasted token: what is listed,
/// how each GitHub failure is worded, and the checksum on download.</summary>
public class GitHubReleasesTests
{
    private sealed class FakeGitHub : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Answer = _ => new HttpResponseMessage(HttpStatusCode.OK);
        public List<HttpRequestMessage> Requests { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(Answer(request));
        }
    }

    private static GitHubReleases Client(FakeGitHub fake) => new(new HttpClient(fake),
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Update:GitHubRepository"] = "owner/repo" }).Build());

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task List_shows_published_releases_that_carry_a_server_package()
    {
        var fake = new FakeGitHub
        {
            Answer = _ => Json("""
            [
              { "tag_name": "v2.9", "name": "v2.9", "draft": false, "published_at": "2026-11-23T10:00:00Z",
                "assets": [ { "id": 7, "name": "ITKnowledgeBase-2.9-win-x64.zip", "size": 1000, "digest": "sha256:ab" } ] },
              { "tag_name": "v3.0", "draft": true, "assets": [ { "id": 8, "name": "ITKnowledgeBase-3.0-win-x64.zip", "size": 1 } ] },
              { "tag_name": "v2.8.1", "name": null, "draft": false, "assets": [ { "id": 9, "name": "notes.txt", "size": 1 } ] }
            ]
            """),
        };

        var list = await Client(fake).ListAsync(" token123 ");

        var r = Assert.Single(list);
        Assert.Equal(("v2.9", 7L, 1000L, "sha256:ab"), (r.Tag, r.AssetId, r.Size, r.Digest));
        var req = Assert.Single(fake.Requests);
        Assert.Equal("https://api.github.com/repos/owner/repo/releases?per_page=15", req.RequestUri!.ToString());
        Assert.Equal("Bearer token123", req.Headers.Authorization!.ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "expired")]
    [InlineData(HttpStatusCode.NotFound, "can't see the repository owner/repo")]
    [InlineData(HttpStatusCode.Forbidden, "refused")]
    [InlineData(HttpStatusCode.BadGateway, "502")]
    public async Task GitHub_failures_are_worded_for_the_admin(HttpStatusCode code, string expected)
    {
        var fake = new FakeGitHub { Answer = _ => new HttpResponseMessage(code) };

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Client(fake).ListAsync("t"));

        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public async Task An_unreachable_GitHub_says_so_and_points_to_upload()
    {
        var fake = new FakeGitHub { Answer = _ => throw new HttpRequestException("No such host") };

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Client(fake).ListAsync("t"));

        Assert.Contains("can't reach GitHub", ex.Message);
    }

    [Fact]
    public async Task A_missing_token_is_refused_before_calling_GitHub()
    {
        var fake = new FakeGitHub();

        await Assert.ThrowsAsync<InvalidOperationException>(() => Client(fake).ListAsync("  "));

        Assert.Empty(fake.Requests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Download_checks_the_package_against_GitHubs_checksum(bool matches)
    {
        var body = Encoding.UTF8.GetBytes("package bytes");
        var digest = "sha256:" + Convert.ToHexString(SHA256.HashData(matches ? body : "other"u8.ToArray())).ToLowerInvariant();
        var fake = new FakeGitHub
        {
            Answer = r => r.Headers.Accept.ToString() == "application/octet-stream"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                : Json($$"""{ "id": 7, "digest": "{{digest}}" }"""),
        };
        using var output = new MemoryStream();

        var act = () => Client(fake).DownloadAsync("t", 7, output);

        if (matches) { await act(); Assert.Equal(body, output.ToArray()); }
        else Assert.Contains("checksum", (await Assert.ThrowsAsync<InvalidOperationException>(act)).Message);
    }
}
