using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

/// <summary>
/// One place for the "linkable/listable content types" and how to resolve their
/// titles and detail URLs, or load one item by type. Previously this switch was copy-pasted across LinkService,
/// ListService, NotificationService and the Search model.
/// </summary>
public static class ContentTypes
{
    public static readonly string[] All = { "Project", "Solution", "Script", "TaskReport", "Request" };

    public static string DetailsUrl(string type, int id) => $"/{type}s/Details/{id}";

    /// <summary>The entity class behind a content type name, or null if the name isn't one.
    /// Used to build a blank item when an approved "create" is replayed.</summary>
    public static Type? ClrType(string type) => type switch
    {
        "Project" => typeof(Project),
        "Solution" => typeof(Solution),
        "Script" => typeof(Script),
        "TaskReport" => typeof(TaskReport),
        "Request" => typeof(Request),
        _ => null
    };

    private static IQueryable<T> Q<T>(DbSet<T> set, bool ignoreFilters) where T : class
        => ignoreFilters ? set.IgnoreQueryFilters() : set;

    /// <summary>Resolve display titles for a set of ids of one content type.
    /// Respects draft visibility unless <paramref name="ignoreFilters"/> is set.</summary>
    public static Task<Dictionary<int, string>> ResolveTitlesAsync(this AppDbContext db, string type,
        IEnumerable<int> ids, bool ignoreFilters = false, CancellationToken ct = default)
    {
        var list = ids.Distinct().ToList();
        return type switch
        {
            "Project" => Q(db.Projects, ignoreFilters).Where(p => list.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct),
            "Solution" => Q(db.Solutions, ignoreFilters).Where(s => list.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Title, ct),
            "Script" => Q(db.Scripts, ignoreFilters).Where(s => list.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Title, ct),
            "TaskReport" => Q(db.TaskReports, ignoreFilters).Where(r => list.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Title, ct),
            "Request" => Q(db.Requests, ignoreFilters).Where(r => list.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Title, ct),
            _ => Task.FromResult(new Dictionary<int, string>())
        };
    }

    /// <summary>Load one item by type and id (tracked, draft filter applied), or null if the
    /// type is unknown or the item doesn't exist / isn't visible.</summary>
    public static async Task<IContentItem?> FindItemAsync(this AppDbContext db, string type, int id, CancellationToken ct = default)
        => type switch
        {
            "Project" => await db.Projects.FindAsync(new object[] { id }, ct),
            "Solution" => await db.Solutions.FindAsync(new object[] { id }, ct),
            "Script" => await db.Scripts.FindAsync(new object[] { id }, ct),
            "TaskReport" => await db.TaskReports.FindAsync(new object[] { id }, ct),
            "Request" => await db.Requests.FindAsync(new object[] { id }, ct),
            _ => null
        };

    /// <summary>Load one item ready to be edited — a Project comes with its editor list, which
    /// both the access check and an approval payload need. <paramref name="ignoreFilters"/> reaches
    /// an item whatever its draft state.</summary>
    public static async Task<IContentItem?> FindEditableAsync(this AppDbContext db, string type, int id,
        bool ignoreFilters = false, CancellationToken ct = default)
        => type == "Project"
            ? await Q(db.Projects, ignoreFilters).Include(p => p.Editors).FirstOrDefaultAsync(p => p.Id == id, ct)
            : await db.FindItemAsync(type, id, ct);

    /// <summary>The item's card fields — the title and the one-line description shown under it —
    /// which differ in name per type (Project has Name/Summary, Script has Title/Description).</summary>
    public static (string Title, string? Description) CardFields(IContentItem item) => item switch
    {
        Project p => (p.Name, p.Summary),
        Solution s => (s.Title, s.Summary),
        Script sc => (sc.Title, sc.Description),
        TaskReport r => (r.Title, r.Summary),
        Request rq => (rq.Title, rq.Summary),
        _ => (item.Title, null)
    };

    /// <summary>Write the card fields back. A null leaves that field as it was.</summary>
    public static void SetCardFields(IContentItem item, string? title, string? description)
    {
        switch (item)
        {
            case Project p:
                if (title is not null) p.Name = title;
                if (description is not null) p.Summary = description;
                break;
            case Solution s:
                if (title is not null) s.Title = title;
                if (description is not null) s.Summary = description;
                break;
            case Script sc:
                if (title is not null) sc.Title = title;
                if (description is not null) sc.Description = description;
                break;
            case TaskReport r:
                if (title is not null) r.Title = title;
                if (description is not null) r.Summary = description;
                break;
            case Request rq:
                if (title is not null) rq.Title = title;
                if (description is not null) rq.Summary = description;
                break;
        }
    }

    /// <summary>Resolve one item's title, or null if it doesn't exist / isn't visible.</summary>
    public static async Task<string?> ResolveTitleAsync(this AppDbContext db, string type, int id,
        bool ignoreFilters = false, CancellationToken ct = default)
    {
        var d = await db.ResolveTitlesAsync(type, new[] { id }, ignoreFilters, ct);
        return d.TryGetValue(id, out var t) ? t : null;
    }
}
