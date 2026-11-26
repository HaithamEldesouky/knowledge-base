using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;

namespace ITKnowledgeBase.Endpoints;

// Editor media/attachment/thumbnail uploads, and file downloads (attachments, script
// source, and the "run in PowerShell" .bat launcher). Anything that changes content goes
// through ApprovalService first, so a non-admin's upload waits for a decision; a newcomer
// step's attachments are the exception (admin/mentor-managed, applied directly).
public static partial class ApiEndpoints
{
    private static void MapFiles(WebApplication app, bool requireLogin)
    {
        // Inline editor media upload (images & videos). Editors and mentors. The bytes are stored, but
        // nothing is published until the surrounding item is saved (and approved).
        app.MapPost("/api/upload", async (IFormFile? file, FileStorageService storage, IUserContext user, CancellationToken ct) =>
        {
            // Mentors edit newcomer steps, whose rich body takes inline media too.
            if (!user.CanWrite && !user.IsMentor) return Results.StatusCode(403);
            if (file is null) return Results.BadRequest(new { error = "No file provided." });
            try
            {
                var (url, kind) = await storage.SaveAsync(file, ct);
                return Results.Ok(new { url, kind });
            }
            catch (InvalidOperationException ex) { return Results.BadRequest(new { error = ex.Message }); }
        }).DisableAntiforgery();

        // Attachment upload. Content items: editors, and a non-admin's upload waits for approval.
        // Newcomer steps: admins and mentors, applied directly.
        app.MapPost("/api/attachments", UploadAttachmentAsync).DisableAntiforgery();

        // Attachment delete. Content items: the Delete capability, and a non-admin's removal waits
        // for approval. Newcomer steps: admins and mentors, applied directly.
        app.MapPost("/api/attachments/{id:int}/delete", DeleteAttachmentAsync).DisableAntiforgery();

        // Attachment download (original file name). Signed-in users only (when login is on).
        var epAttDownload = app.MapGet("/attachments/{id:int}/download", DownloadAttachmentAsync);
        if (requireLogin) epAttDownload.RequireAuthorization();

        // Script code download as a file. Signed-in users only (when login is on).
        var epScriptDownload = app.MapGet("/scripts/{id:int}/download", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var s = await db.Scripts.FindAsync(new object[] { id }, ct);
            if (s is null) return Results.NotFound();
            var ext = s.Language switch
            {
                "powershell" => ".ps1", "bash" => ".sh", "cmd" => ".bat", "python" => ".py",
                "sql" => ".sql", "javascript" => ".js", "yaml" => ".yml", "ini" => ".ini",
                "xml" => ".xml", _ => ".txt"
            };
            var safe = SafeFileName(s.Title);
            var bytes = System.Text.Encoding.UTF8.GetBytes(s.Code ?? string.Empty);
            return Results.File(bytes, "text/plain", safe + ext);
        });
        if (requireLogin) epScriptDownload.RequireAuthorization();

        // "Run in PowerShell": downloads a .bat launcher the user double-clicks to run the script.
        var epRun = app.MapGet("/scripts/{id:int}/run", async (int id, AppDbContext db, CancellationToken ct) =>
        {
            var s = await db.Scripts.FindAsync(new object[] { id }, ct);
            if (s is null) return Results.NotFound();
            var safe = SafeFileName(s.Title);
            var bytes = System.Text.Encoding.UTF8.GetBytes(BuildRunBat(s));
            return Results.File(bytes, "application/octet-stream", "Run-" + safe + ".bat");
        });
        if (requireLogin) epRun.RequireAuthorization();
    }

    /// <summary>The /api/attachments upload handler. Takes <b>one or more</b> files in the
    /// <c>file</c> field; each is validated and stored on its own, so one bad file does not
    /// cost the rest of the selection.
    /// <para>
    /// A step (<see cref="RoadmapService.OwnerType"/>) is not a content type: it is gated on
    /// admin/mentor and never goes to approval. For everyone else a non-admin's upload waits for
    /// a decision, and a selection of N files becomes <b>one</b> pending change carrying all N -
    /// the queue keeps one change per item and a second submission would supersede the first, so
    /// one change per file would quietly drop every file but the last.
    /// </para></summary>
    public static async Task<IResult> UploadAttachmentAsync(HttpRequest req, AppDbContext db, FileStorageService storage,
        AttachmentTextExtractor extractor, IUserContext user, ApprovalService approvals, ActivityService activity, CancellationToken ct)
    {
        var form = await req.ReadFormAsync(ct);
        var ownerType = form["ownerType"].ToString();
        var step = ownerType == RoadmapService.OwnerType;
        if (step ? !RoadmapService.CanManage(user) : !user.CanWrite) return Results.StatusCode(403);
        // The Read gate lets a mentor without Read reach this path for steps; a content item still needs Read.
        if (!step && !user.CanRead) return Results.StatusCode(403);

        // "file" is what the panel sends for each selected file; take everything else too, so a
        // caller that names the field differently is not silently ignored.
        var files = form.Files.Where(f => f.Name == "file").ToList();
        if (files.Count == 0) files = form.Files.ToList();
        if (files.Count == 0) return Results.BadRequest(new { error = "No file provided." });
        if (!step && !ContentTypes.All.Contains(ownerType)) return Results.BadRequest(new { error = "Invalid owner type." });
        if (!int.TryParse(form["ownerId"], out var ownerId)) return Results.BadRequest(new { error = "Invalid owner id." });
        if (step)
        {
            var stepItem = await db.RoadmapItems.FindAsync(new object[] { ownerId }, ct);
            if (stepItem is null) return Results.BadRequest(new { error = "Invalid owner id." });
            // A step tailored for one newcomer: only an admin or that newcomer's own mentor.
            if (!await MentorService.CanManageStepAsync(db, user, stepItem, ct)) return Results.StatusCode(403);
        }
        else
        {
            // A project's files follow its access list, as its Edit page does.
            if (!await ProjectAccess.MayEditAsync(db, ownerType, ownerId, user, ct)) return Results.StatusCode(403);
        }

        var accepted = new List<Attachment>();
        var failed = new List<object>();
        foreach (var file in files)
        {
            try
            {
                var (url, size, contentType) = await storage.SaveAttachmentAsync(file, ct);
                var att = new Attachment
                {
                    OwnerType = ownerType, OwnerId = ownerId,
                    FileName = Path.GetFileName(file.FileName),
                    Url = url, SizeBytes = size, ContentType = contentType,
                    UploadedBy = user.Name
                };
                // Index the file's text (PDF / Word / text) for full-text search.
                att.TextContent = extractor.Extract(storage.LocalPath(url), att.FileName);
                accepted.Add(att);
            }
            catch (InvalidOperationException ex)
            {
                failed.Add(new { fileName = Path.GetFileName(file.FileName), error = ex.Message });
            }
        }

        // Nothing usable in the whole selection: say so as a failure rather than a silent success.
        if (accepted.Count == 0)
            return Results.BadRequest(new { error = ((dynamic)failed[0]).error, failed });

        if (!step && await approvals.RequiresApprovalAsync(ownerType, ct))
        {
            // The change is titled with the item it lands on; the file names ride in the payload,
            // which is where the queue, the bell and the mail read them from (ApprovalService.Label.cs).
            await approvals.SubmitAsync(ApprovalService.AttachmentChangeType, "Create", ownerType, ownerId,
                await db.ResolveTitleAsync(ownerType, ownerId, ignoreFilters: true, ct) ?? ownerType,
                new { Files = accepted.Select(a => new { a.FileName, a.Url, a.SizeBytes, a.ContentType, a.TextContent }).ToList() },
                ct: ct);
            return Results.Ok(new
            {
                pending = true,
                message = ApprovalService.SubmittedMessage,
                submitted = accepted.Count,
                failed
            });
        }

        db.Attachments.AddRange(accepted);
        await db.SaveChangesAsync(ct);
        foreach (var a in accepted) await activity.LogAsync("Created", "Attachment", ownerId, a.FileName);
        return Results.Ok(new
        {
            uploaded = accepted.Select(a => new { a.Id, a.FileName, a.SizeBytes }).ToList(),
            failed
        });
    }

    /// <summary>The attachment download handler. The parent item is loaded through the draft
    /// query filter first, so a draft's files are served only to those who may see the draft;
    /// anyone else gets a 404, as for a missing file. A newcomer step has no drafts, but a step
    /// tailored for one newcomer is a 404 to anyone who may not track them.
    /// <para>The Read gate lets a mentor without Read reach this endpoint for their newcomers'
    /// step files, so a content item's file still needs Read here: 403 without it.</para></summary>
    public static async Task<IResult> DownloadAttachmentAsync(int id, AppDbContext db, FileStorageService storage,
        IUserContext user, CancellationToken ct)
    {
        var att = await db.Attachments.FindAsync(new object[] { id }, ct);
        if (att is null) return Results.NotFound();
        if (att.OwnerType != RoadmapService.OwnerType && !user.CanRead) return Results.StatusCode(403);
        var visible = att.OwnerType == RoadmapService.OwnerType
            ? await StepVisibleAsync(att.OwnerId, db, user, ct)
            : await db.FindItemAsync(att.OwnerType, att.OwnerId, ct) is not null;
        if (!visible) return Results.NotFound();
        var local = storage.LocalPath(att.Url);
        if (!File.Exists(local)) return Results.NotFound();
        return Results.File(local, att.ContentType ?? "application/octet-stream", att.FileName);
    }

    // A template step's files are everyone's; a step tailored for one newcomer serves its files
    // only to those who may track that newcomer (themselves, their mentor, an admin), as Step does.
    private static async Task<bool> StepVisibleAsync(int stepId, AppDbContext db, IUserContext user, CancellationToken ct)
    {
        var item = await db.RoadmapItems.FindAsync(new object[] { stepId }, ct);
        if (item is null) return false;
        return item.IsTemplate || await MentorService.CanTrackAsync(db, user, item.NewcomerUsername, ct);
    }

    private static string SafeFileName(string title) => string.Join("_", title.Split(Path.GetInvalidFileNameChars()));

    /// <summary>Builds the "Run" launcher .bat for a script, with a self-elevation prologue when RunAsAdmin is set.</summary>
    public static string BuildRunBat(Script s)
    {
        // Self-elevation: relaunch under UAC if not already elevated, then restore the
        // working directory the elevated relaunch loses (it starts in System32).
        var elevate = s.RunAsAdmin
            ? "net session >nul 2>&1\r\n" +
              "if %errorlevel% neq 0 (\r\n" +
              "    powershell -NoProfile -Command \"Start-Process -FilePath '%~f0' -Verb RunAs\"\r\n" +
              "    exit /b\r\n" +
              ")\r\n" +
              "cd /d \"%~dp0\"\r\n"
            : "";
        if (s.Language == "powershell")
        {
            // -EncodedCommand takes base64 of UTF-16LE; avoids all quoting/newline issues.
            var b64 = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(s.Code ?? ""));
            return "@echo off\r\n" + elevate +
                   "powershell -NoProfile -ExecutionPolicy Bypass -NoExit -EncodedCommand " + b64 + "\r\n";
        }
        // cmd / batch
        return "@echo off\r\n" + elevate + (s.Code ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\npause\r\n";
    }
}
