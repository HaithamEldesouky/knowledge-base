using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Data;

/// <summary>One-time (idempotent) startup passes that fix up data left behind by earlier
/// versions of the app — run once each on startup, from <see cref="DatabaseStartup"/>.</summary>
public static class StartupBackfills
{
    /// <summary>One-time (idempotent) pass to extract searchable text from attachments
    /// uploaded before full-text indexing existed. Rows are only processed once: a null
    /// result is stored as "" so they aren't retried on every startup.</summary>
    public static void BackfillAttachmentText(AppDbContext db, FileStorageService storage, AttachmentTextExtractor extractor)
    {
        var pending = db.Attachments.Where(a => a.TextContent == null).ToList();
        if (pending.Count == 0) return;
        foreach (var a in pending)
        {
            var local = storage.LocalPath(a.Url);
            a.TextContent = (File.Exists(local) ? extractor.Extract(local, a.FileName) : null) ?? string.Empty;
        }
        db.SaveChanges();
    }

    /// <summary>Fill the transcript of any featured video whose captions were attached without
    /// going through a save (e.g. set directly in the DB), so search finds it. Idempotent: a
    /// captions file with nothing to read stores "" so it isn't retried on every startup.</summary>
    public static void BackfillVideoTranscripts(AppDbContext db, FeaturedVideoService video)
    {
        var pending = db.Projects.IgnoreQueryFilters().Where(p => p.VideoCaptionsUrl != null && p.VideoTranscript == null)
            .AsEnumerable<IFeaturedVideo>()
            .Concat(db.RoadmapItems.Where(i => i.VideoCaptionsUrl != null && i.VideoTranscript == null))
            .ToList();
        if (pending.Count == 0) return;
        foreach (var item in pending)
            item.VideoTranscript = video.TranscriptFor(item.VideoCaptionsUrl) ?? string.Empty;
        db.SaveChanges();
    }

    /// <summary>Give every content item that has no thumbnail its category cover
    /// (<see cref="CategoryCovers"/>), for rows saved before <see cref="CategoryCoverInterceptor"/>
    /// existed or written straight into the DB. Idempotent: only fills empties.</summary>
    public static void BackfillThumbnails(AppDbContext db)
    {
        bool changed = false;
        void Fill(IEnumerable<IContentItem> items)
        {
            foreach (var item in items.Where(x => string.IsNullOrWhiteSpace(x.ThumbnailUrl)))
            { item.ThumbnailUrl = CategoryCovers.For(item); changed = true; }
        }
        Fill(db.Projects.IgnoreQueryFilters().ToList());
        Fill(db.Solutions.IgnoreQueryFilters().ToList());
        Fill(db.Scripts.IgnoreQueryFilters().ToList());
        Fill(db.TaskReports.IgnoreQueryFilters().ToList());
        Fill(db.Requests.IgnoreQueryFilters().ToList());
        if (changed) db.SaveChanges();
    }

    /// <summary>Migrate the legacy single AppSetting.ApiKey into the ApiKeys table (runs once).
    /// Also replaces any plain-text key with its hash (<see cref="ApiKey.Hash"/>) and clears the
    /// legacy AppSetting.ApiKey, so no secret stays readable in the database. Idempotent.</summary>
    public static void BackfillApiKeys(AppDbContext db)
    {
        var s = db.Settings.Find(1);
        if (s is not null && !string.IsNullOrEmpty(s.ApiKey))
        {
            if (!db.ApiKeys.Any())
                db.ApiKeys.Add(new ApiKey { Name = "Default", KeyHash = ApiKey.Hash(s.ApiKey), CreatedBy = "System", CreatedAt = DateTime.UtcNow });
            s.ApiKey = null;
        }

        foreach (var k in db.ApiKeys.Where(k => k.Key != "").ToList())
        {
            k.KeyHash = ApiKey.Hash(k.Key);
            k.Key = string.Empty;
        }
        if (db.ChangeTracker.HasChanges()) db.SaveChanges();
    }
}
