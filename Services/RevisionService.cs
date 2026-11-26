using System.Text.Json;
using System.Text.RegularExpressions;
using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

/// <summary>
/// Captures and restores point-in-time snapshots of the editable fields of content items,
/// and lists them as versions. Snapshots are stored as JSON in Revisions.
/// </summary>
public class RevisionService
{
    private readonly AppDbContext _db;
    public RevisionService(AppDbContext db) => _db = db;

    // Editable fields captured per entity type.
    private static readonly Dictionary<string, string[]> Fields = new()
    {
        ["Project"] = new[] { "Name", "Summary", "OwnerUsername", "ThumbnailUrl", "HowToUseHtml", "BuildDocsHtml", "Tags", "VideoUrl", "VideoCaptionsUrl" },
        ["Solution"] = new[] { "Title", "Category", "Summary", "ThumbnailUrl", "ContentHtml", "Tags", "ProjectId", "TicketCount" },
        ["Script"] = new[] { "Title", "Description", "Language", "Code", "Tags", "SolutionId", "ProjectId", "RunAsAdmin" },
        ["TaskReport"] = new[] { "Title", "Category", "OwnerUsername", "Summary", "ThumbnailUrl", "ContentHtml", "Tags", "ProjectId" },
        ["Request"] = new[] { "Title", "Category", "Handling", "TemplateName", "Summary", "ThumbnailUrl", "ContentHtml", "Tags" },
    };

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = false };

    public static string TitleOf(object entity) => entity switch
    {
        Project p => p.Name,
        Solution s => s.Title,
        Script sc => sc.Title,
        TaskReport r => r.Title,
        Request rq => rq.Title,
        _ => "(item)"
    };

    /// <summary>Serialize the entity's editable fields to JSON.</summary>
    public string Serialize(string type, object entity)
    {
        var props = entity.GetType().GetProperties();
        var dict = new Dictionary<string, object?>();
        foreach (var name in Fields[type])
        {
            var p = props.FirstOrDefault(x => x.Name == name);
            if (p != null) dict[name] = p.GetValue(entity);
        }
        return JsonSerializer.Serialize(dict, JsonOpts);
    }

    /// <summary>Queue a revision row capturing the entity's current state (caller saves).</summary>
    public void Capture(string type, int id, IContentItem entity, string? editedBy)
    {
        _db.Revisions.Add(new Revision
        {
            EntityType = type,
            EntityId = id,
            Title = TitleOf(entity),
            SnapshotJson = Serialize(type, entity),
            EditedBy = editedBy,
            EditedAt = DateTime.UtcNow,
            SavedBy = entity.UpdatedBy,
            SavedAt = entity.UpdatedAt
        });
    }

    /// <summary>Every version of an item, newest first: the live state, then each captured
    /// revision. Numbered from 1 (the oldest recorded); each names the fields it changed.</summary>
    public async Task<List<ItemVersion>> VersionsAsync(string type, IContentItem item)
    {
        var revisions = await _db.Revisions
            .Where(r => r.EntityType == type && r.EntityId == item.Id)
            .OrderBy(r => r.Id)
            .ToListAsync();

        var versions = new List<ItemVersion>();
        string? older = null;
        foreach (var r in revisions)
        {
            versions.Add(new ItemVersion(versions.Count + 1, r.Id, r.SavedBy, r.SavedAt,
                older is null ? [] : ChangedFields(type, older, r.SnapshotJson)));
            older = r.SnapshotJson;
        }
        var live = Serialize(type, item);
        versions.Add(new ItemVersion(versions.Count + 1, null, item.UpdatedBy, item.UpdatedAt,
            older is null ? [] : ChangedFields(type, older, live)));
        versions.Reverse();
        return versions;
    }

    /// <summary>An item's versions and the one to show. When <paramref name="revisionId"/> names
    /// one of its revisions, that snapshot is applied onto <paramref name="item"/> — pass an
    /// untracked instance, it is for display only. Null when the id is not a version of this item.</summary>
    public async Task<(List<ItemVersion> Versions, ItemVersion Shown)?> ShowVersionAsync(string type, IContentItem item, int? revisionId)
    {
        var versions = await VersionsAsync(type, item);
        if (revisionId is null) return (versions, versions[0]);

        var revision = await _db.Revisions
            .FirstOrDefaultAsync(r => r.Id == revisionId && r.EntityType == type && r.EntityId == item.Id);
        if (revision is null) return null;
        Apply(type, item, revision.SnapshotJson);
        return (versions, versions.Single(v => v.RevisionId == revisionId));
    }

    /// <summary>The labels of the versioned fields that differ between two snapshots, in
    /// <see cref="Fields"/> order. A field missing from an older snapshot counts as null.</summary>
    public static List<string> ChangedFields(string type, string olderJson, string newerJson)
    {
        var older = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(olderJson) ?? new();
        var newer = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(newerJson) ?? new();
        static string Raw(Dictionary<string, JsonElement> d, string name)
            => d.TryGetValue(name, out var el) ? el.GetRawText() : "null";
        return Fields[type].Where(f => Raw(older, f) != Raw(newer, f)).Select(Label).ToList();
    }

    /// <summary>A field name as a reader says it: "HowToUseHtml" → "How to use", "ProjectId" → "Project".</summary>
    private static string Label(string field)
    {
        var name = Regex.Replace(field, "(Html|Url|Id|Username)$", "");
        var words = Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ");
        return words[..1] + words[1..].ToLowerInvariant();
    }

    /// <summary>Apply a stored JSON snapshot back onto an entity instance.</summary>
    public void Apply(string type, object entity, string snapshotJson)
    {
        var doc = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(snapshotJson) ?? new();
        var props = entity.GetType().GetProperties();
        foreach (var name in Fields[type])
        {
            if (!doc.TryGetValue(name, out var el)) continue;
            var p = props.FirstOrDefault(x => x.Name == name);
            if (p is null || !p.CanWrite) continue;
            object? value = el.ValueKind == JsonValueKind.Null
                ? null
                : JsonSerializer.Deserialize(el.GetRawText(), p.PropertyType);
            p.SetValue(entity, value);
        }
    }
}
