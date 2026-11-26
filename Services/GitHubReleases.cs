using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace ITKnowledgeBase.Services;

/// <summary>
/// Reads the private repository's releases with a token the admin pastes for each use. The token
/// is passed per call and never stored, logged or echoed back. Every failure becomes an
/// <see cref="InvalidOperationException"/> worded for the admin (expired token, no access, GitHub
/// unreachable from the server).
/// </summary>
public sealed class GitHubReleases
{
    private readonly HttpClient _http;
    private readonly string _repo;

    public GitHubReleases(HttpClient http, IConfiguration config)
    {
        _http = http;
        _repo = config["Update:GitHubRepository"] ?? "";
        _http.BaseAddress ??= new Uri("https://api.github.com/");
        _http.Timeout = TimeSpan.FromMinutes(10);
    }

    public record Release(string Tag, string Name, DateTime? PublishedAt, long AssetId, string AssetName, long Size, string? Digest);

    /// <summary>The newest releases that carry a server package, newest first.</summary>
    public async Task<IReadOnlyList<Release>> ListAsync(string token, CancellationToken ct = default)
    {
        using var res = await SendAsync(token, $"repos/{_repo}/releases?per_page=15", "application/vnd.github+json", ct);
        using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var list = new List<Release>();
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.TryGetProperty("draft", out var d) && d.GetBoolean()) continue;
            var asset = r.GetProperty("assets").EnumerateArray().FirstOrDefault(a =>
            {
                var n = a.GetProperty("name").GetString() ?? "";
                return n.StartsWith("ITKnowledgeBase-", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
            });
            if (asset.ValueKind != JsonValueKind.Object) continue;
            list.Add(new Release(
                r.GetProperty("tag_name").GetString() ?? "",
                r.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String ? nm.GetString()! : "",
                r.TryGetProperty("published_at", out var p) && p.ValueKind == JsonValueKind.String ? p.GetDateTime() : null,
                asset.GetProperty("id").GetInt64(), asset.GetProperty("name").GetString()!, asset.GetProperty("size").GetInt64(),
                asset.TryGetProperty("digest", out var dg) && dg.ValueKind == JsonValueKind.String ? dg.GetString() : null));
        }
        return list;
    }

    /// <summary>Download a release asset into <paramref name="output"/>. Checks it against the SHA-256
    /// GitHub publishes for it, when there is one. GitHub answers with a redirect to its file store;
    /// HttpClient drops the Authorization header on that cross-host hop, so the token stays with GitHub.</summary>
    public async Task DownloadAsync(string token, long assetId, Stream output, CancellationToken ct = default)
    {
        string? digest = null;
        using (var meta = await SendAsync(token, $"repos/{_repo}/releases/assets/{assetId}", "application/vnd.github+json", ct))
        using (var doc = await JsonDocument.ParseAsync(await meta.Content.ReadAsStreamAsync(ct), cancellationToken: ct))
            if (doc.RootElement.TryGetProperty("digest", out var dg) && dg.ValueKind == JsonValueKind.String) digest = dg.GetString();

        using var res = await SendAsync(token, $"repos/{_repo}/releases/assets/{assetId}", "application/octet-stream", ct);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            await using var body = await res.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[81920];
            int read;
            while ((read = await body.ReadAsync(buffer, ct)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
            }
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new InvalidOperationException("The download from GitHub was interrupted. Try again, or use Upload file instead.");
        }
        if (digest is { } d && d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
            && !Convert.ToHexString(hash.GetHashAndReset()).Equals(d[7..], StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The downloaded package does not match GitHub's checksum. Try again.");
    }

    private async Task<HttpResponseMessage> SendAsync(string token, string path, string accept, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("Paste a GitHub token first.");
        if (string.IsNullOrWhiteSpace(_repo)) throw new InvalidOperationException("No GitHub repository is configured (Update:GitHubRepository).");
        using var req = new HttpRequestMessage(HttpMethod.Get, path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
        req.Headers.Accept.ParseAdd(accept);
        req.Headers.UserAgent.ParseAdd("ITKnowledgeBase-Updater");
        req.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        HttpResponseMessage res;
        try { res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct); }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new InvalidOperationException("The server can't reach GitHub. Check that it may connect to github.com, or use Upload file instead.");
        }
        if (res.IsSuccessStatusCode) return res;
        var code = res.StatusCode;
        res.Dispose();
        throw new InvalidOperationException(code switch
        {
            HttpStatusCode.Unauthorized => "GitHub rejected the token: it has expired, been revoked or was mistyped. Create a new one and try again.",
            HttpStatusCode.NotFound => $"The token can't see the repository {_repo}. Give it read access to Contents on that repository.",
            HttpStatusCode.Forbidden or (HttpStatusCode)429 => "GitHub refused the request (too many requests, or the token lacks access). Wait a minute and try again.",
            _ => $"GitHub answered {(int)code}. Try again later, or use Upload file instead.",
        });
    }
}
