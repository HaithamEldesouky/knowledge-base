using System.Reflection;
using System.Text.Json;
using ITKnowledgeBase.Models;

namespace ITKnowledgeBase.Services;

// Turning a content item into a reviewable payload and back. A pending update is built on a
// detached copy of the item, so running the page's field-copy lambda never touches the live row.
public partial class ApprovalService
{
    /// <summary>Fields the submitter doesn't choose — identity, audit stamps and the view
    /// counter are stamped when the change is applied, not carried in the payload. The review
    /// stamp is written only by Mark as reviewed, so an approved change never rewinds it.</summary>
    private static readonly HashSet<string> NotSubmitted =
        new(StringComparer.Ordinal) { "Id", "ViewCount", "CreatedAt", "CreatedBy", "UpdatedAt", "UpdatedBy", "LastReviewedAt" };

    /// <summary>Key holding a project's allowed-editor list, which isn't a scalar field.</summary>
    public const string EditorsKey = "__editors";

    /// <summary>The item's submitted fields as a name → value dictionary, plus a project's
    /// editor list. This is what an admin reviews and what approving replays.</summary>
    public static Dictionary<string, object?> Snapshot(IContentItem item)
    {
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var p in Submittable(item.GetType()))
            dict[p.Name] = p.GetValue(item);
        if (item is Project project)
            dict[EditorsKey] = project.Editors.Select(e => e.Username).OrderBy(u => u).ToList();
        return dict;
    }

    /// <summary>A detached copy an <c>apply</c> lambda can safely be run against. Scalars are
    /// copied (including Id, which field-copy lambdas read) and a project's editors are cloned
    /// as loose rows the change tracker never sees.</summary>
    public static IContentItem Clone(IContentItem item)
    {
        var type = item.GetType();
        var clone = (IContentItem)Activator.CreateInstance(type)!;
        foreach (var p in type.GetProperties())
            if (p.CanRead && p.CanWrite && IsScalar(p.PropertyType))
                p.SetValue(clone, p.GetValue(item));
        if (item is Project source && clone is Project copy)
            copy.Editors = source.Editors.Select(e => new ProjectEditor { Username = e.Username }).ToList();
        return clone;
    }

    /// <summary>Write a submitted payload onto an item. The editor list is applied only when the
    /// payload carries one (so a project keeps its access list when the change didn't touch it).</summary>
    public static void ApplyPayload(IContentItem item, string payloadJson)
    {
        var doc = Read(payloadJson);
        foreach (var p in Submittable(item.GetType()))
        {
            if (!doc.TryGetValue(p.Name, out var el)) continue;
            var value = el.ValueKind == JsonValueKind.Null ? null : JsonSerializer.Deserialize(el.GetRawText(), p.PropertyType);
            p.SetValue(item, value);
        }

        if (item is Project project && doc.TryGetValue(EditorsKey, out var editors) && editors.ValueKind == JsonValueKind.Array)
        {
            var wanted = editors.EnumerateArray().Select(e => e.GetString() ?? "")
                .Where(u => !string.IsNullOrWhiteSpace(u) && u != project.OwnerUsername).ToHashSet();
            project.Editors.RemoveAll(e => !wanted.Contains(e.Username));
            foreach (var u in wanted)
                if (!project.Editors.Any(e => e.Username == u))
                    project.Editors.Add(new ProjectEditor { Username = u });
        }
    }

    private static IEnumerable<PropertyInfo> Submittable(Type type)
        => type.GetProperties().Where(p => p.CanRead && p.CanWrite
            && !NotSubmitted.Contains(p.Name) && IsScalar(p.PropertyType));

    private static bool IsScalar(Type type)
    {
        var t = Nullable.GetUnderlyingType(type) ?? type;
        return t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal)
            || t == typeof(DateTime) || t == typeof(DateTimeOffset) || t == typeof(Guid);
    }
}
