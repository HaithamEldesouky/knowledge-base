using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using ITKnowledgeBase.Models;
using Microsoft.Extensions.DependencyInjection;

namespace ITKnowledgeBase.Services;

// Edit then approve: the card's Approver opens a pending content change in the item's normal
// form, corrects it and approves the corrected version in one step. The corrected fields become
// the change's payload, so approving still replays it through ContentService as the original
// author (ADR 0004) — one revision, credited to them — and the log and the author's notice say
// which fields the approver changed.
public partial class ApprovalService
{
    /// <summary>The fields an approver may correct, per type: what the type's own Edit page copies
    /// (its <c>CopyFields</c>), less ownership, a project's editor list, the thumbnail, the
    /// featured video (its upload is for editors and mentors, which an Approver need not be) and
    /// <c>IsPublished</c> (the author's choice: an approved draft stays a draft). Every other field keeps the
    /// value the author submitted.</summary>
    public static readonly IReadOnlyDictionary<string, HashSet<string>> EditableFields = new Dictionary<string, HashSet<string>>
    {
        ["Project"] = new(StringComparer.Ordinal) { "Name", "Summary", "Tags", "HowToUseHtml", "BuildDocsHtml" },
        ["Solution"] = new(StringComparer.Ordinal) { "Title", "Category", "Summary", "Tags", "TicketCount", "ContentHtml", "ProjectId" },
        ["Script"] = new(StringComparer.Ordinal) { "Title", "Description", "Language", "Code", "Tags", "SolutionId", "ProjectId",
            "RunAsAdmin" },
        ["TaskReport"] = new(StringComparer.Ordinal) { "Title", "Category", "Summary", "Tags", "ContentHtml", "ProjectId" },
        ["Request"] = new(StringComparer.Ordinal) { "Title", "Category", "Handling", "Summary", "Tags", "ContentHtml" },
    };

    /// <summary>Only a new or edited content item has a form to edit; a deletion, an attachment,
    /// a note or a link is approved or rejected as it stands.</summary>
    public static bool CanEditBeforeApproval(PendingChange c)
        => c.Action != "Delete" && ContentTypes.ClrType(c.ChangeType) is not null;

    /// <summary>A pending change the current user may edit before approving, and the item as the
    /// change would leave it — a detached copy of the live item (or a new one, for a create) with
    /// the submitted payload written on — to pre-fill the form. Null when the change is gone or
    /// decided, isn't theirs to decide (their own change included, as for approving), or can't be
    /// edited. The item is null when the item the change belongs to no longer exists.</summary>
    public async Task<(PendingChange change, IContentItem? item)?> EditableAsync(int id, CancellationToken ct = default)
    {
        var c = await _db.PendingChanges.FindAsync(new object[] { id }, ct);
        if (c is null || c.Status != PendingStatus.Pending || !CanEditBeforeApproval(c)) return null;
        if (!await CanDecideAsync(c, ct) || IsOwnChange(c)) return null;
        IContentItem item;
        if (c.Action == "Create")
        {
            item = (IContentItem)Activator.CreateInstance(ContentTypes.ClrType(c.ChangeType)!)!;
        }
        else
        {
            var existing = await _db.FindEditableAsync(c.ChangeType, c.TargetId, ignoreFilters: true, ct);
            if (existing is null) return (c, null);
            item = Clone(existing);
        }
        ApplyPayload(item, c.PayloadJson);
        return (c, item);
    }

    /// <summary>Approve a pending content change with the approver's corrections. The caller (the
    /// form) has already sanitised and validated <paramref name="edited"/>; this replaces the
    /// payload with it and runs the normal approve sequence. Only <see cref="EditableFields"/> are
    /// taken from it; the rest stay as submitted. On failure the payload is left as submitted.</summary>
    public async Task<(bool ok, string? error)> ApproveEditedAsync(int id, IContentItem edited, CancellationToken ct = default)
    {
        var change = await _db.PendingChanges.FindAsync(new object[] { id }, ct);
        if (change is null) return (false, "That change no longer exists.");
        if (!CanEditBeforeApproval(change) || ContentTypes.ClrType(change.ChangeType) != edited.GetType())
            return (false, "Only a new or edited item can be edited before approval.");

        var submitted = change.PayloadJson;
        var submittedTitle = change.Title;
        var allowed = EditableFields[change.ChangeType];
        var merged = Read(submitted).ToDictionary(kv => kv.Key, kv => (object?)kv.Value, StringComparer.Ordinal);
        foreach (var (field, value) in Snapshot(edited))
            if (allowed.Contains(field)) merged[field] = value;
        var payload = JsonSerializer.Serialize(merged, JsonOpts);
        var edits = ChangedFields(submitted, payload, _services.GetRequiredService<HtmlSanitizerService>());
        change.PayloadJson = payload;
        // The log, the bell and the mail name the item as it will be published.
        change.Title = Trim(edited.Title, 260);

        var result = await ApproveAsync(id, edits, ct);
        if (!result.ok) { change.PayloadJson = submitted; change.Title = submittedTitle; }
        return result;
    }

    /// <summary>The fields whose value differs between two payloads, in name order. Values are
    /// compared normalised — HTML sanitised and reduced to its text (the editor rewrites markup
    /// on load, so an untouched rich field posts back different tags), line endings and
    /// surrounding blanks ignored, null as empty — so a form posted back unchanged reports no
    /// edits. A change of formatting alone is therefore not named.</summary>
    private static List<string> ChangedFields(string beforeJson, string afterJson, HtmlSanitizerService san)
    {
        var before = Read(beforeJson);
        var after = Read(afterJson);
        return after.Where(kv => !before.TryGetValue(kv.Key, out var old) || Normalised(kv.Key, old, san) != Normalised(kv.Key, kv.Value, san))
            .Select(kv => kv.Key == EditorsKey ? "Project editors" : kv.Key)
            .OrderBy(k => k, StringComparer.Ordinal).ToList();
    }

    private static string Normalised(string field, JsonElement value, HtmlSanitizerService san)
    {
        if (value.ValueKind == JsonValueKind.Null) return "";
        if (value.ValueKind != JsonValueKind.String) return value.GetRawText();
        var s = value.GetString() ?? "";
        if (field.EndsWith("Html", StringComparison.Ordinal))
        {
            var text = Regex.Replace(san.Sanitize(s) ?? "", "<[^>]*>", " ");
            return Regex.Replace(WebUtility.HtmlDecode(text), @"\s+", " ").Trim();
        }
        return s.Replace("\r\n", "\n").Trim();
    }
}
