using ITKnowledgeBase.Data;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

/// <summary>The rule behind the Read gate middleware in <c>Program.cs</c>: a signed-in user without
/// the Read capability keeps their account but reaches no content. A mentor without Read still
/// reaches the Newcomer pages, the endpoints those pages call, and the uploaded media a step shows;
/// a newcomer a mentor is tracking reaches their own checklist, its step pages and their steps'
/// files, and nothing else. Kept apart from <c>Program.cs</c> so a test can call it.</summary>
public static class ReadGate
{
    // Their own account, the pages that explain the refusal, and the static assets those pages need.
    public static bool ReachableWithoutRead(PathString path) =>
        path.StartsWithSegments("/Account") || path.StartsWithSegments("/AccessDenied")
        || path.StartsWithSegments("/Error") || path.StartsWithSegments("/css")
        || path.StartsWithSegments("/js") || path.StartsWithSegments("/lib")
        || path.StartsWithSegments("/img") || path.StartsWithSegments("/favicon.ico")
        || path.StartsWithSegments("/ITKnowledgeBase.styles.css");

    // A signed-in user without Read is refused, except on the paths above. The Mentor capability
    // is newcomer duties only, so a mentor also reaches the Newcomer pages (/GetStarted) without
    // Read; those pages do their own mentor/newcomer checks.
    public static bool Refuses(PathString path, IUserContext user) =>
        user.IsAuthenticated && !user.CanRead && !ReachableWithoutRead(path)
        && !(user.IsMentor && MentorReachable(path));

    /// <summary><see cref="Refuses"/>, plus the exceptions that need the database. A mentor
    /// without Read may load an uploaded file under /media when a newcomer step uses it (an image
    /// in its body, its featured video or captions, or one of its attachments). Any other /media
    /// file stays behind Read. The step must be one the mentor may see (a template step, or one
    /// tailored for a newcomer they mentor), and the file must not also be used outside the steps.
    /// A paired newcomer without Read reaches <see cref="NewcomerReachable"/> — their own checklist,
    /// its step pages and their steps' attachment downloads — and step media on the same file-by-file
    /// terms, which serve them a template step's files and their own tailored steps' files only.</summary>
    public static async Task<bool> RefusesAsync(PathString path, IUserContext user, AppDbContext db, CancellationToken ct = default)
    {
        if (!Refuses(path, user)) return false;
        var media = path.StartsWithSegments("/media");
        if (!media)
        {
            // Off /media the only question left is the newcomer's own checklist and step pages;
            // Refuses has already settled everything else, including the mentor's exception.
            if (!NewcomerReachable(path)) return true;
            return !await IsPairedNewcomerAsync(db, user.Username, ct);
        }
        // Step media: a mentor is eligible on their capability alone, so ask the database only for
        // the others. Eligibility just opens the file-by-file checks below; it does not serve the file.
        var eligibleForStepMedia = user.IsMentor || await IsPairedNewcomerAsync(db, user.Username, ct);
        if (!eligibleForStepMedia) return true;
        var url = path.Value!;
        // Uploads are stored lower-case (guid + lower-cased extension), and the file system serves
        // /media case-insensitively. A case variant would dodge the exact-match checks below, so
        // anything not already lower-case stays behind Read.
        if (url != url.ToLowerInvariant()) return true;
        return await UsedOutsideStepsAsync(url, db, ct) || !await StepUsesAsync(url, db, user, ct);
    }

    // The Newcomer pages plus the endpoints they call: step uploads and attachments, attachment
    // downloads, the bell's notification links, and the user's own notifications page and
    // mark-all-read. Each endpoint checks capabilities itself.
    // /media is decided in RefusesAsync, file by file.
    private static bool MentorReachable(PathString path) =>
        path.StartsWithSegments("/GetStarted") || path.StartsWithSegments("/api/upload")
        || path.StartsWithSegments("/api/attachments") || path.StartsWithSegments("/attachments")
        || path.StartsWithSegments("/n") || path.StartsWithSegments("/Notifications")
        || path.StartsWithSegments("/api/notifications");

    // What a newcomer a mentor is tracking reaches without Read: their own checklist and its step
    // pages, and the downloads of the files a step shows. Narrower than MentorReachable — they
    // manage nothing, so the upload and attachment-editing endpoints stay behind Read. The download
    // endpoint refuses a non-step attachment to a Read-less user and checks whose step it is.
    // /media is decided in RefusesAsync, file by file.
    private static bool NewcomerReachable(PathString path) =>
        path.StartsWithSegments("/GetStarted") || path.StartsWithSegments("/attachments");

    /// <summary>Someone an admin paired with a mentor: a MentorAssignment names them as the
    /// newcomer. Public so <see cref="HomePage"/> routes a Read-less user on the same question the
    /// gate asks, instead of repeating the query.</summary>
    public static Task<bool> IsPairedNewcomerAsync(AppDbContext db, string username, CancellationToken ct = default) =>
        db.MentorAssignments.AnyAsync(a => a.NewcomerUsername == username, ct);

    // A step the user may see uses the file: in its body, as its featured video or captions, or as
    // one of its attachments. A template step is everyone's; a tailored one only for those who may
    // track its newcomer, as the step download endpoint decides.
    private static async Task<bool> StepUsesAsync(string url, AppDbContext db, IUserContext user, CancellationToken ct)
    {
        var attachedTo = db.Attachments
            .Where(a => a.OwnerType == RoadmapService.OwnerType && a.Url == url).Select(a => a.OwnerId);
        var newcomers = await db.RoadmapItems
            .Where(i => i.VideoUrl == url || i.VideoCaptionsUrl == url
                || (i.ContentHtml != null && i.ContentHtml.Contains(url)) || attachedTo.Contains(i.Id))
            .Select(i => i.NewcomerUsername).Distinct().ToListAsync(ct);
        foreach (var newcomer in newcomers)
            if (newcomer is null || await MentorService.CanTrackAsync(db, user, newcomer, ct)) return true;
        return false;
    }

    // A mentor saves step bodies and video fields directly, so they could paste in the URL of any
    // upload. A file anything outside the newcomer steps references (a content item, a past version,
    // a pending change, a content item's attachment) stays behind Read, whatever a step says.
    private static async Task<bool> UsedOutsideStepsAsync(string url, AppDbContext db, CancellationToken ct) =>
        await db.Attachments.AnyAsync(a => a.OwnerType != RoadmapService.OwnerType && a.Url == url, ct)
        || await db.Projects.IgnoreQueryFilters().AnyAsync(p => p.ThumbnailUrl == url || p.VideoUrl == url
            || p.VideoCaptionsUrl == url || (p.HowToUseHtml != null && p.HowToUseHtml.Contains(url))
            || (p.BuildDocsHtml != null && p.BuildDocsHtml.Contains(url)), ct)
        || await db.Solutions.IgnoreQueryFilters().AnyAsync(s => s.ThumbnailUrl == url
            || (s.ContentHtml != null && s.ContentHtml.Contains(url)), ct)
        || await db.Scripts.IgnoreQueryFilters().AnyAsync(s => s.ThumbnailUrl == url
            || (s.Description != null && s.Description.Contains(url)), ct)
        || await db.TaskReports.IgnoreQueryFilters().AnyAsync(r => r.ThumbnailUrl == url
            || (r.ContentHtml != null && r.ContentHtml.Contains(url)), ct)
        || await db.Requests.IgnoreQueryFilters().AnyAsync(r => r.ThumbnailUrl == url
            || (r.ContentHtml != null && r.ContentHtml.Contains(url)), ct)
        || await db.Revisions.AnyAsync(r => r.SnapshotJson.Contains(url), ct)
        || await db.PendingChanges.AnyAsync(c => c.PayloadJson.Contains(url)
            || (c.BeforeJson != null && c.BeforeJson.Contains(url)), ct);
}
