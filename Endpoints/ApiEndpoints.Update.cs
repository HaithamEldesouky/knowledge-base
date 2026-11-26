using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;

namespace ITKnowledgeBase.Endpoints;

// Update the app from Account & settings (admins only): stage a package (upload or GitHub),
// start, roll back, cancel, and the status the card polls. UpdateService holds the rules.
public static partial class ApiEndpoints
{
    private static void MapUpdate(WebApplication app)
    {
        app.MapGet("/api/update/status", (IUserContext user, UpdateService updates) =>
            !user.IsAdmin ? Results.StatusCode(403) : Results.Ok(updates.GetState()));

        app.MapGet("/api/update/log", (IUserContext user, UpdateService updates) =>
            !user.IsAdmin ? Results.StatusCode(403)
            : File.Exists(updates.LogFile) ? Results.File(updates.LogFile, "text/plain; charset=utf-8") : Results.NotFound());

        app.MapPost("/api/update/upload", UploadPackageAsync).DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(MaxPackageBytes))
            .WithFormOptions(multipartBodyLengthLimit: MaxPackageBytes);

        app.MapPost("/api/update/github/releases", async (TokenInput input, IUserContext user, GitHubReleases github, UpdateService updates, CancellationToken ct) =>
        {
            if (!user.IsAdmin) return Results.StatusCode(403);
            return await Refusable(async () =>
            {
                var releases = await github.ListAsync(input.Token ?? "", ct);
                return Results.Ok(releases.Select(r => new
                {
                    r.Tag, r.Name, r.PublishedAt, r.AssetId, r.Size,
                    Kind = updates.KindOf(r.Tag.TrimStart('v', 'V')),
                }));
            });
        });

        app.MapPost("/api/update/github/download", async (DownloadInput input, IUserContext user, GitHubReleases github, UpdateService updates, CancellationToken ct) =>
        {
            if (!user.IsAdmin) return Results.StatusCode(403);
            return await Refusable(async () =>
            {
                var staged = await updates.StageAsync(s => github.DownloadAsync(input.Token ?? "", input.AssetId, s, ct), "GitHub", user.Name, ct);
                return Results.Ok(new { staged.Version, Kind = updates.KindOf(staged.Version) });
            });
        });

        app.MapPost("/api/update/start", async (IUserContext user, UpdateService updates, CancellationToken ct) =>
            !user.IsAdmin ? Results.StatusCode(403) : await Refusable(async () => Results.Ok(await updates.StartAsync(user.Name, ct))));

        app.MapPost("/api/update/rollback", async (IUserContext user, UpdateService updates, CancellationToken ct) =>
            !user.IsAdmin ? Results.StatusCode(403) : await Refusable(async () => Results.Ok(await updates.RollbackAsync(user.Name, ct))));

        app.MapPost("/api/update/cancel", (IUserContext user, UpdateService updates) =>
            !user.IsAdmin ? Results.StatusCode(403) : Results.Ok(new { cancelled = updates.Cancel() }));
    }

    /// <summary>The largest package upload: 1 GB, so a release that outgrows the 200 MB file limit
    /// (today's is about 160 MB) still installs. IIS lets it through on web.config's site-wide limit (MaxRestoreBytes).</summary>
    public const long MaxPackageBytes = 1L << 30;

    /// <summary>The /api/update/upload handler: stage an uploaded package zip. Answers the package's
    /// version and whether it is an update, a reinstall or a downgrade, for the confirm step.</summary>
    public static async Task<IResult> UploadPackageAsync(HttpRequest req, IUserContext user, UpdateService updates, CancellationToken ct)
    {
        if (!user.IsAdmin) return Results.StatusCode(403);
        if (!req.HasFormContentType) return Results.BadRequest(new { error = "No file provided." });
        var form = await req.ReadFormAsync(ct);
        var file = form.Files["file"];
        if (file is null) return Results.BadRequest(new { error = "No file provided." });
        if (!file.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return Results.BadRequest(new { error = "Choose the package .zip (ITKnowledgeBase-x.y-win-x64.zip)." });
        return await Refusable(async () =>
        {
            var staged = await updates.StageAsync(async s => { await using var input = file.OpenReadStream(); await input.CopyToAsync(s, ct); },
                "Upload", user.Name, ct);
            return Results.Ok(new { staged.Version, Kind = updates.KindOf(staged.Version) });
        });
    }

    /// <summary>A refusal from the update services (bad package, expired token, update running…) as a 400 the card shows.</summary>
    private static async Task<IResult> Refusable(Func<Task<IResult>> action)
    {
        try { return await action(); }
        catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
    }

    private sealed record TokenInput(string? Token);
    private sealed record DownloadInput(string? Token, long AssetId);
}
