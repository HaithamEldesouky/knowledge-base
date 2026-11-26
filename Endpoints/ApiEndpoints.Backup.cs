using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;

namespace ITKnowledgeBase.Endpoints;

// Full-database backup/restore (zip of kb.db + uploads), admins only.
public static partial class ApiEndpoints
{
    private static void MapBackup(WebApplication app)
    {
        app.MapGet("/api/backup", DownloadBackupAsync);
        app.MapPost("/api/restore", RestoreBackupAsync).DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(MaxRestoreBytes))
            .WithFormOptions(multipartBodyLengthLimit: MaxRestoreBytes);
    }

    /// <summary>The largest backup zip a restore accepts: 4 GB, IIS request filtering's ceiling
    /// (<c>maxAllowedContentLength</c> is a uint). Only this endpoint gets it — a backup carries every
    /// uploaded video, so it outgrows the 200 MB file limit everything else keeps. Restore is
    /// admin-only and spools the upload to disk, never to memory. web.config's site-wide
    /// maxAllowedContentLength is set to it (never a per-path location: see web.config).</summary>
    public const long MaxRestoreBytes = uint.MaxValue;

    /// <summary>The /api/backup handler: a zip of the database (consistent snapshot) + uploaded
    /// media. Admins only — the zip is a full copy of every item, account and setting.</summary>
    public static async Task<IResult> DownloadBackupAsync(IUserContext user, BackupService backup, CancellationToken ct)
    {
        if (!user.IsAdmin) return Results.StatusCode(403);
        var bytes = await backup.CreateAsync(ct);
        return Results.File(bytes, "application/zip", $"kb-backup-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
    }

    /// <summary>The /api/restore handler: replaces kb.db and uploads/ with a backup zip's contents.
    /// Admins only — it overwrites the whole knowledge base.</summary>
    public static async Task<IResult> RestoreBackupAsync(HttpRequest req, IUserContext user, BackupService backup,
        IServiceScopeFactory scopes, CancellationToken ct)
    {
        if (!user.IsAdmin) return Results.StatusCode(403);
        if (!req.HasFormContentType) return Results.BadRequest(new { error = "No file provided." });
        var form = await req.ReadFormAsync(ct);
        var file = form.Files["file"];
        if (file is null) return Results.BadRequest(new { error = "No file provided." });
        if (!file.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return Results.BadRequest(new { error = "Please upload a .zip backup file." });

        try
        {
            await using var stream = file.OpenReadStream();
            await backup.RestoreAsync(stream, ct);
            // A restore replaces kb.db directly (bypassing EF), so the save-interceptor can't see
            // it — refresh the semantic index in the background so search reflects restored content.
            _ = Task.Run(async () =>
            {
                using var scope = scopes.CreateScope();
                var index = scope.ServiceProvider.GetRequiredService<SearchIndexService>();
                if (index.Available) await index.RebuildAsync();
            });
            return Results.Ok(new { ok = true });
        }
        catch (InvalidDataException ex) { return Results.BadRequest(new { error = ex.Message }); }
        catch (Exception ex) { return Results.BadRequest(new { error = "Restore failed: " + ex.Message }); }
    }
}
