using System.Text.Json;
using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ITKnowledgeBase.Pages.Approvals;

/// <summary>How the queue shows a changed field's values: as text, as rendered rich text, or as a picture.</summary>
public enum DiffKind { Text, Html, Image }

/// <summary>One changed field, as the queue shows it: what it was and what it would become.</summary>
public record FieldDiff(string Field, string Before, string After, DiffKind Kind = DiffKind.Text);

public class IndexModel : PageModel
{
    private readonly ApprovalService _approvals;
    private readonly IUserContext _user;
    public IndexModel(ApprovalService approvals, IUserContext user) { _approvals = approvals; _user = user; }

    public List<PendingChange> Pending { get; set; } = new();
    public List<PendingChange> Decided { get; set; } = new();

    /// <summary>The readable line for each pending link change, keyed by change id. A link's
    /// payload carries raw types and ids, which say nothing to a reviewer, so the titles are
    /// resolved here — it needs the database, which the diff helpers below do not.</summary>
    public Dictionary<int, string> LinkSummaries { get; set; } = new();

    /// <summary>The change type a cross-link is queued under.</summary>
    public const string LinkChangeType = ApprovalService.LinkChangeType;

    public async Task<IActionResult> OnGetAsync([FromServices] AppDbContext db)
    {
        // A card's Approver (any admin, or the one user it names) sees only that card's changes.
        if (!await _approvals.IsApproverAsync()) return RedirectToPage("/AccessDenied");
        Pending = await _approvals.QueueAsync();
        Decided = await _approvals.DecidedAsync(50);
        LinkSummaries = await ResolveLinkSummariesAsync(db, Pending, HttpContext.RequestAborted);
        UserNames = await db.Users.ToDictionaryAsync(u => u.Username.ToLower(), u => u.DisplayName, HttpContext.RequestAborted);
        return Page();
    }

    /// <summary>Login id (lower case) → display name, so an owner or an editor list reads as people
    /// ("Jane Doe"), not logins ("jane.doe").</summary>
    public Dictionary<string, string> UserNames { get; set; } = new();

    /// <summary>A login as the person's name; N/A, blanks and unknown logins are shown as they are.</summary>
    public string NameOf(string login)
        => UserNames.TryGetValue(login.Trim().ToLowerInvariant(), out var name) && !string.IsNullOrWhiteSpace(name) ? name : login;

    /// <summary><see cref="DiffOf(PendingChange, Func{string, string}?)"/> with people shown by name.</summary>
    public List<FieldDiff> Diff(PendingChange change) => DiffOf(change, NameOf);

    /// <summary>"Link: Solution Backups ↔ Script Nightly run" for a link change, or null for any
    /// other change — and for a link payload too old or too partial to name both ends, which
    /// keeps its field table.</summary>
    public string? LinkSummaryFor(PendingChange change)
        => LinkSummaries.TryGetValue(change.Id, out var text) ? text : null;

    /// <summary>Read each link change's two ends and name them — the presenter does the work
    /// (<see cref="ApprovalService.LinkSummariesAsync"/>), so the queue, the bells and the mails
    /// name a link the same way.</summary>
    public static Task<Dictionary<int, string>> ResolveLinkSummariesAsync(AppDbContext db,
        IEnumerable<PendingChange> changes, CancellationToken ct = default)
        => ApprovalService.LinkSummariesAsync(db, changes, ct);

    /// <summary>Show Edit then approve? Not for a deletion or a non-content change, and not on the
    /// current user's own change, which they may not approve either.</summary>
    public bool CanEditBeforeApproval(PendingChange change)
        => ApprovalService.CanEditBeforeApproval(change) && !_approvals.IsOwnChange(change);

    /// <summary>Is this the viewer's own stuck change? It reaches the queue only because an admin
    /// may decide it (see #247), but the submitter themselves still may not — show it waiting
    /// instead of Approve/Reject buttons that would just error.</summary>
    public bool IsOwnChange(PendingChange change) => _approvals.IsOwnChange(change);

    public async Task<IActionResult> OnPostApproveAsync(int id)
    {
        if (!await _approvals.IsApproverAsync()) return RedirectToPage("/AccessDenied");
        var (ok, error) = await _approvals.ApproveAsync(id);
        if (ok) TempData["Msg"] = "Change approved.";
        else TempData["Err"] = error;
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostRejectAsync(int id, string? reason)
    {
        if (!await _approvals.IsApproverAsync()) return RedirectToPage("/AccessDenied");
        var (ok, error) = await _approvals.RejectAsync(id, reason);
        if (ok) TempData["Msg"] = "Change rejected; the author has been told why.";
        else TempData["Err"] = error;
        return RedirectToPage();
    }

    /// <summary>What actually changes, field by field. A create shows every submitted field;
    /// a delete has nothing to compare, so the caller shows the item instead.</summary>
    public static List<FieldDiff> DiffOf(PendingChange change, Func<string, string>? nameOf = null)
    {
        var after = ApprovalService.Read(change.PayloadJson);
        var before = ApprovalService.Read(change.BeforeJson);
        var props = ModelType(change.ChangeType)?.GetProperties() ?? [];
        var diffs = new List<(int Order, FieldDiff Diff)>();
        foreach (var (field, value) in after)
        {
            // The owner and a project's editors are logins; show them as the people they name.
            var people = nameOf is not null && (field == "OwnerUsername" || field == ApprovalService.EditorsKey);
            string ShowField(JsonElement v) => people ? ShowPeople(v, nameOf!) : Show(v);
            var now = ShowField(value);
            var was = before.TryGetValue(field, out var old) ? ShowField(old) : "";
            if (was == now) continue;
            var prop = props.FirstOrDefault(p => p.Name == field);
            var kind = field.EndsWith("Html") ? DiffKind.Html : field == "ThumbnailUrl" ? DiffKind.Image : DiffKind.Text;
            var order = prop is null ? int.MaxValue : Array.IndexOf(props, prop);
            diffs.Add((order, new FieldDiff(Label(field, prop), was, now, kind)));
        }
        // In the order the form shows them (title first), not alphabetical by internal name.
        return diffs.OrderBy(d => d.Order).ThenBy(d => d.Diff.Field).Select(d => d.Diff).ToList();
    }

    /// <summary>The entity class a change is about ("TaskReport" → <see cref="TaskReport"/>), for
    /// its field labels and order; null for kinds that are not content items.</summary>
    private static Type? ModelType(string changeType)
        => typeof(Project).Assembly.GetType($"{typeof(Project).Namespace}.{changeType}");

    /// <summary>Where the change's item lives, or null for an item that doesn't exist yet.</summary>
    public static string? LinkFor(PendingChange change)
        => change.TargetId > 0 && ContentTypes.All.Contains(change.TargetType)
            ? ContentTypes.DetailsUrl(change.TargetType, change.TargetId)
            : null;

    /// <summary>Was the content item submitted unpublished? Approving keeps it a draft, so the
    /// queue says so.</summary>
    public static bool IsDraft(PendingChange change)
        => change.Action != "Delete" && ContentTypes.All.Contains(change.ChangeType)
           && ApprovalService.Read(change.PayloadJson).TryGetValue(nameof(IContentItem.IsPublished), out var v)
           && v.ValueKind == JsonValueKind.False;

    /// <summary>The change's label, sentence-cased for a heading.</summary>
    public static string Headline(PendingChange c) => ApprovalService.Headline(c);

    /// <summary>A field as the form names it ([Display] on the entity: ContentHtml → "Details",
    /// OwnerUsername → "Owner"), else the internal name split into words.</summary>
    private static string Label(string field, System.Reflection.PropertyInfo? prop)
    {
        if (field == ApprovalService.EditorsKey) return "Project editors";
        if (field == nameof(IContentItem.IsPublished)) return "Published";
        var display = prop?.GetCustomAttributes(typeof(System.ComponentModel.DataAnnotations.DisplayAttribute), true)
            .OfType<System.ComponentModel.DataAnnotations.DisplayAttribute>().FirstOrDefault()?.Name;
        if (!string.IsNullOrEmpty(display)) return display;
        var name = System.Text.RegularExpressions.Regex.Replace(field, "(Html|Url|Id|Username)$", "");
        var words = System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ");
        return words.Length == 0 ? field : words[..1] + words[1..].ToLowerInvariant();
    }

    private static string ShowPeople(JsonElement value, Func<string, string> nameOf) => value.ValueKind switch
    {
        JsonValueKind.String => nameOf(value.GetString() ?? ""),
        JsonValueKind.Array => string.Join(", ", value.EnumerateArray().Select(e => nameOf(e.ToString()))),
        _ => Show(value)
    };

    private static string Show(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => "",
        JsonValueKind.String => value.GetString() ?? "",
        JsonValueKind.True => "Yes",
        JsonValueKind.False => "No",
        JsonValueKind.Array => string.Join(", ", value.EnumerateArray().Select(e => e.ToString())),
        _ => value.ToString()
    };
}
