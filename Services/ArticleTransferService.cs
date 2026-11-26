using System.Reflection;
using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

/// <summary>What a field in the Word file holds, so import knows how to read it back.</summary>
internal enum TransferKind { Text, Owner, Project, Solution }

/// <summary>One row of the field table at the top of an exported Word file, bound to an entity property.</summary>
internal sealed record TransferField(string Label, string Property, TransferKind Kind = TransferKind.Text);

/// <summary>One body section of the Word file: a "Heading 1" with the property's content under it. <paramref name="IsCode"/>
/// marks plain text (a script) rather than rich HTML.</summary>
internal sealed record TransferSection(string Heading, string Property, bool IsCode = false);

/// <summary>What is carried for one content type. Export and import both read this, so the file one writes is
/// the file the other reads.</summary>
internal sealed record TransferSpec(string Type, string Noun, TransferField[] Fields, TransferSection[] Sections);

/// <summary>What an import found: values for the entity's properties (by property name) ready to put in the Create
/// form, and notes for the person — what was skipped or could not be matched.</summary>
public sealed record ImportResult(Dictionary<string, string?> Values, List<string> Notes);

/// <summary>
/// Moves one article in and out of the Knowledge Base as a Word document. <b>Export</b> writes a zip: <c>article.docx</c>
/// (a table of the fields, then the body under headings, inline images embedded) and a <c>media/</c> folder with the
/// thumbnail, the featured video and its captions, and the attachments. <b>Import</b> reads that zip, or a plain .docx, and
/// returns what to pre-fill the Create form with — it saves nothing, so validation, sanitising and approval still apply.
/// <para>Only .docx is understood; the older binary .doc is refused. Files an import stores (images, video, captions,
/// the thumbnail) go through <see cref="FileStorageService"/> and its rules; attachments are listed but not imported,
/// because an attachment needs the article to exist first.</para>
/// </summary>
public sealed partial class ArticleTransferService
{
    private readonly AppDbContext _db;
    private readonly FileStorageService _storage;
    private readonly HtmlSanitizerService _san;

    public ArticleTransferService(AppDbContext db, FileStorageService storage, HtmlSanitizerService san)
    {
        _db = db; _storage = storage; _san = san;
    }

    /// <summary>The Word file inside the zip.</summary>
    public const string DocumentName = "article.docx";

    // A built-in cover picture (/img/seed/…) is written here; an uploaded one travels in media/ and leaves this blank.
    private static readonly TransferField Cover = new("Cover image", "ThumbnailUrl");

    private static readonly Dictionary<string, TransferSpec> Specs = new()
    {
        ["Solution"] = new("Solution", "solution",
            new TransferField[]
            {
                new("Title", "Title"), new("Category", "Category"), new("Summary", "Summary"), new("Tags", "Tags"),
                new("Related project", "ProjectId", TransferKind.Project), Cover,
            },
            new TransferSection[] { new("Details", "ContentHtml") }),
        ["TaskReport"] = new("TaskReport", "task or report",
            new TransferField[]
            {
                new("Title", "Title"), new("Category", "Category"), new("Owner", "OwnerUsername", TransferKind.Owner),
                new("Summary", "Summary"), new("Tags", "Tags"), new("Related project", "ProjectId", TransferKind.Project), Cover,
            },
            new TransferSection[] { new("Details", "ContentHtml") }),
        ["Script"] = new("Script", "script",
            new TransferField[]
            {
                new("Title", "Title"), new("Language", "Language"), new("Description", "Description"), new("Tags", "Tags"),
                new("Related solution", "SolutionId", TransferKind.Solution), new("Related project", "ProjectId", TransferKind.Project),
                Cover,
            },
            new TransferSection[] { new("Code", "Code", IsCode: true) }),
        ["Project"] = new("Project", "project",
            new TransferField[]
            {
                new("Title", "Name"), new("Summary", "Summary"), new("Owner", "OwnerUsername", TransferKind.Owner), new("Tags", "Tags"),
                new("Featured video link", "VideoUrl"), new("Featured video length (seconds)", "VideoDurationSeconds"), Cover,
            },
            new TransferSection[] { new("How to use", "HowToUseHtml"), new("Build & setup documentation", "BuildDocsHtml") }),
    };

    /// <summary>The types that can be exported and imported.</summary>
    public static bool CanTransfer(string type) => Specs.ContainsKey(type);

    private static TransferSpec SpecFor(string type) =>
        Specs.TryGetValue(type, out var s) ? s : throw new InvalidOperationException($"'{type}' can't be exported or imported.");

    private static PropertyInfo Prop(object item, string name) =>
        item.GetType().GetProperty(name) ?? throw new InvalidOperationException($"{item.GetType().Name} has no {name}.");

    /// <summary>Read a file and fill <paramref name="item"/> — the Create form's bound model — with what it carried.
    /// Returns the notes to show the person; throws <see cref="InvalidOperationException"/> when the file can't be used.</summary>
    public async Task<IReadOnlyList<string>> ImportIntoAsync(string type, IContentItem item, IFormFile? file, CancellationToken ct = default)
    {
        var result = await ImportAsync(type, file, ct);
        Apply(item, result);
        return result.Notes;
    }

    /// <summary>Put an import's values into a new item (the Create form's bound model). Only fields the file carried
    /// are touched, and an unreadable value is skipped.</summary>
    public static void Apply(IContentItem item, ImportResult result)
    {
        foreach (var (property, value) in result.Values)
        {
            var p = item.GetType().GetProperty(property);
            if (p is null || !p.CanWrite) continue;
            if (p.PropertyType == typeof(int?))
                p.SetValue(item, int.TryParse(value, out var n) ? n : null);
            else if (p.PropertyType == typeof(string))
                p.SetValue(item, value);
        }
    }
}
