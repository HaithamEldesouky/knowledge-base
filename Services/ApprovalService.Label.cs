using System.Text.Json;
using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;

namespace ITKnowledgeBase.Services;

// How a pending change reads, in one place: the kind of change ("note", "task report",
// "attachment", "link"), the item it is on, and the detail that names it (the files an upload
// carries, the two ends of a link). The queue, the bells, the mails and the deletion warning all
// read a change from here, so the wording is one edit rather than a string per caller.
public partial class ApprovalService
{
    /// <summary>The change type a file carries.</summary>
    public const string AttachmentChangeType = "Attachment";

    /// <summary>The change type a note carries (the site calls a comment a note).</summary>
    public const string CommentChangeType = "Comment";

    /// <summary>The change type a cross-link carries.</summary>
    public const string LinkChangeType = "Link";

    /// <summary>A type as a reader sees it at the start of a phrase: "Task report", "Solution",
    /// "Attachment" — never the raw "TaskReport".</summary>
    public static string TypeName(string type) => type == "TaskReport" ? "Task report" : type;

    /// <summary>What a change is called mid-sentence: "note", "task report", "attachment".</summary>
    public static string KindName(string changeType)
        => changeType == CommentChangeType ? "note" : TypeName(changeType).ToLowerInvariant();

    /// <summary>"new solution", "script edit", "attachment deletion" — the kind and the action,
    /// without the item or the detail.</summary>
    public static string Describe(PendingChange c)
    {
        var what = KindName(c.ChangeType);
        return c.Action switch
        {
            "Create" => $"new {what}",
            "Delete" => $"{what} deletion",
            _ => $"{what} edit"
        };
    }

    /// <summary>What names the change inside its item — the file(s) an upload or a removal
    /// carries, quoted. Null for a change its kind and item already name (a note, an item edit).
    /// A note deletion is named by the start of the note's text, so several on one item can be
    /// told apart; one queued before its payload carried the text has none.</summary>
    public static string? DetailOf(PendingChange c)
    {
        if (c.ChangeType == CommentChangeType && c.Action == "Delete")
            return Str(Read(c.PayloadJson), "Body") is { } body && body.Trim().Length > 0 ? $"“{Excerpt(body)}”" : null;
        if (c.ChangeType != AttachmentChangeType) return null;
        var files = FilesOf(c);
        return files.Count switch
        {
            0 => null,
            1 => $"“{files[0].Name}”",
            _ => $"“{files[0].Name}” and {files.Count - 1} more"
        };
    }

    /// <summary>The kind with its detail: "new attachment “config-Z.txt”", "note deletion".</summary>
    public static string Detailed(PendingChange c)
        => DetailOf(c) is { } detail ? $"{Describe(c)} {detail}" : Describe(c);

    /// <summary>The item the change is on, or null when nothing on the change names it — an
    /// attachment change queued before #328 carries the file name in its title instead.</summary>
    public static string? ItemOf(PendingChange c)
    {
        if (string.IsNullOrEmpty(c.Title)) return null;
        return c.ChangeType == AttachmentChangeType && TitleIsFileName(c) ? null : c.Title;
    }

    /// <summary>What a mail's subject line names: the item the change is on, falling back to the
    /// change's own title when nothing else names it.</summary>
    public static string SubjectOf(PendingChange c) => ItemOf(c) ?? c.Title;

    /// <summary>The whole label: "new attachment “config-Z.txt” on “Runbook X”", "new solution
    /// “Backups”". A link is named by <see cref="SummaryAsync"/>, which can read its two ends.</summary>
    public static string Summary(PendingChange c)
    {
        if (ItemOf(c) is not { } item) return Detailed(c);
        // An item's own change is named by the item; a note, a file or a link sits "on" it.
        return ContentTypes.All.Contains(c.ChangeType) ? $"{Describe(c)} “{item}”" : $"{Detailed(c)} on “{item}”";
    }

    /// <summary>The change's label, sentence-cased for a heading.</summary>
    public static string Headline(PendingChange c)
    {
        var label = Detailed(c);
        return label.Length == 0 ? label : char.ToUpper(label[0]) + label[1..];
    }

    /// <summary>The files a pending upload carries, as the queue lists them: "config-Z.txt (13 B)"
    /// or "3 files: a.txt (1 KB), b.txt (2 KB), c.txt (12 KB)". Null for any other change, and for
    /// a removal, whose heading already names the file.</summary>
    public static string? FilesLine(PendingChange c)
    {
        if (c.ChangeType != AttachmentChangeType || c.Action == "Delete") return null;
        var files = FilesOf(c);
        if (files.Count == 0) return null;
        var listed = string.Join(", ", files.Select(f => f.Size > 0 ? $"{f.Name} ({Bytes(f.Size)})" : f.Name));
        return files.Count == 1 ? listed : $"{files.Count} files: {listed}";
    }

    /// <summary><see cref="Detailed"/>, with a link's two ends read from the database: "new link
    /// between Solution “Backups” and Script “Nightly run”". A link whose payload doesn't name both
    /// ends — every deletion queued before #340, which carries only the link's id — falls back to <see cref="Summary"/>,
    /// so the card it was filed on still names it ("link deletion on “Solution X”").</summary>
    public Task<string> DetailedAsync(PendingChange c, CancellationToken ct = default)
        => DetailedAsync(c, null, ct);

    /// <inheritdoc cref="DetailedAsync(PendingChange, CancellationToken)"/>
    /// <param name="gone">An item just deleted, which the database can no longer name: a link end
    /// pointing at it reads as its title rather than "Solution #20".</param>
    private async Task<string> DetailedAsync(PendingChange c, GoneItem? gone, CancellationToken ct)
    {
        if (c.ChangeType != LinkChangeType) return Detailed(c);
        var ends = await LinkEndsAsync(_db, new[] { c }, gone, ct);
        return ends.TryGetValue(c.Id, out var e) ? $"{Describe(c)} between {e.From} and {e.To}" : Summary(c);
    }

    /// <summary>The line a bell reads: <see cref="Summary"/>, except that a link is named by its
    /// two ends — adding "on “X”" would just repeat one of them.</summary>
    public Task<string> SummaryAsync(PendingChange c, CancellationToken ct = default)
        => SummaryAsync(c, null, ct);

    /// <inheritdoc cref="SummaryAsync(PendingChange, CancellationToken)"/>
    private async Task<string> SummaryAsync(PendingChange c, GoneItem? gone, CancellationToken ct)
        => c.ChangeType == LinkChangeType ? await DetailedAsync(c, gone, ct) : Summary(c);

    /// <summary>An item deleted a moment ago, named by the title its deleter still held.</summary>
    private readonly record struct GoneItem(string Type, int Id, string Title);

    /// <summary>Both ends of each pending link change, named "Solution “Backups”". Titles are
    /// resolved draft-aware (<c>ignoreFilters</c>), so an end that is someone else's draft still
    /// reads as its title; an end whose item has been deleted falls back to "Script #12". A change
    /// whose payload is too old or too partial to name both ends is left out.</summary>
    public static Task<Dictionary<int, (string From, string To)>> LinkEndsAsync(AppDbContext db,
        IEnumerable<PendingChange> changes, CancellationToken ct = default)
        => LinkEndsAsync(db, changes, null, ct);

    /// <inheritdoc cref="LinkEndsAsync(AppDbContext, IEnumerable{PendingChange}, CancellationToken)"/>
    private static async Task<Dictionary<int, (string From, string To)>> LinkEndsAsync(AppDbContext db,
        IEnumerable<PendingChange> changes, GoneItem? gone, CancellationToken ct)
    {
        var ends = new List<(int ChangeId, string FromType, int FromId, string ToType, int ToId)>();
        foreach (var change in changes.Where(c => c.ChangeType == LinkChangeType))
        {
            var payload = Read(change.PayloadJson);
            var (fromType, fromId) = (Str(payload, "FromType") ?? "", Int(payload, "FromId"));
            var (toType, toId) = (Str(payload, "ToType") ?? "", Int(payload, "ToId"));
            if (fromId <= 0 || toId <= 0) continue;
            if (!ContentTypes.All.Contains(fromType) || !ContentTypes.All.Contains(toType)) continue;
            ends.Add((change.Id, fromType, fromId, toType, toId));
        }
        if (ends.Count == 0) return new Dictionary<int, (string, string)>();

        var titles = new Dictionary<(string Type, int Id), string>();
        var wanted = ends.SelectMany(e => new[] { (Type: e.FromType, Id: e.FromId), (Type: e.ToType, Id: e.ToId) });
        foreach (var group in wanted.GroupBy(w => w.Type))
        {
            var found = await db.ResolveTitlesAsync(group.Key, group.Select(w => w.Id), ignoreFilters: true, ct);
            foreach (var (id, title) in found) titles[(group.Key, id)] = title;
        }
        if (gone is { } g && !string.IsNullOrWhiteSpace(g.Title)) titles.TryAdd((g.Type, g.Id), g.Title);

        return ends.ToDictionary(e => e.ChangeId,
            e => (Named(titles, e.FromType, e.FromId), Named(titles, e.ToType, e.ToId)));
    }

    /// <summary>"Link: Solution “Backups” ↔ Script “Nightly run”" per link change — what the
    /// queue shows instead of the raw ids the payload carries.</summary>
    public static async Task<Dictionary<int, string>> LinkSummariesAsync(AppDbContext db,
        IEnumerable<PendingChange> changes, CancellationToken ct = default)
        => (await LinkEndsAsync(db, changes, ct))
            .ToDictionary(kv => kv.Key, kv => $"Link: {kv.Value.From} ↔ {kv.Value.To}");

    private static string Named(Dictionary<(string Type, int Id), string> titles, string type, int id)
        => titles.TryGetValue((type, id), out var title) ? $"{TypeName(type)} “{title}”" : $"{TypeName(type)} #{id}";

    /// <summary>The files a pending attachment change carries. One upload of several files lists
    /// them under "Files"; a change queued before that carries the one file's fields flat; an
    /// older removal carries none at all and holds the file name in its title, so that is read
    /// as the file — an old change still names its file.</summary>
    private static List<(string Name, long Size)> FilesOf(PendingChange c)
    {
        var payload = Read(c.PayloadJson);
        var files = new List<(string Name, long Size)>();
        if (payload.TryGetValue("Files", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in list.EnumerateArray())
            {
                if (f.ValueKind != JsonValueKind.Object) continue;
                if (!f.TryGetProperty("FileName", out var name) || name.ValueKind != JsonValueKind.String) continue;
                files.Add((name.GetString() ?? "", f.TryGetProperty("SizeBytes", out var size)
                    && size.ValueKind == JsonValueKind.Number ? size.GetInt64() : 0));
            }
        }
        else if (Str(payload, "FileName") is { Length: > 0 } one)
        {
            files.Add((one, payload.TryGetValue("SizeBytes", out var size)
                && size.ValueKind == JsonValueKind.Number ? size.GetInt64() : 0));
        }
        if (files.Count == 0 && !string.IsNullOrEmpty(c.Title)) files.Add((c.Title, 0));
        return files;
    }

    /// <summary>Does this attachment change hold the file name in its Title rather than the
    /// item's — the shape every attachment change had before #328?</summary>
    private static bool TitleIsFileName(PendingChange c)
    {
        var files = FilesOf(c);   // falls back to the Title itself when the payload names no file
        if (files.Count == 0) return false;
        var legacy = files.Count == 1 ? files[0].Name : $"{files[0].Name} and {files.Count - 1} more";
        return c.Title == files[0].Name || c.Title == legacy;
    }

    /// <summary>A note's text cut to one short line: whitespace collapsed, at most 60 characters.</summary>
    private static string Excerpt(string text)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= 60 ? line : line[..59].TrimEnd() + "…";
    }

    /// <summary>A byte count as the queue shows it ("13 B", "1.4 MB").</summary>
    private static string Bytes(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB" };
        double size = bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
        return $"{size:0.#} {units[unit]}";
    }
}
