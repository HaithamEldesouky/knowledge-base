using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

public sealed partial class ArticleTransferService
{
    private const int MaxZipEntries = 500;
    private const long MaxZipBytes = 1024L * 1024 * 1024;

    private static readonly Regex FirstTable = new(@"^\s*<table>.*?</table>", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex EmptyImage = new("""<img\b[^>]*\bsrc=""[^>]*>""", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // The converter emits plain <ul>/<ol> for Word lists, nested for a sub-level, but the editor (and the HTML we
    // store) keeps every list flat: one <ol> whose <li> carry data-list="bullet|ordered" and, below the top level,
    // class="ql-indent-N" (see site.css's note by the matching CSS rules). Without this, a re-imported bullet list
    // has no data-list marker and comes back as a numbered list, and a sub-level keeps a nesting the editor can't read.
    private static readonly Regex ListTag = new(@"<(/?)(ul|ol|li)\b([^>]*)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // A checklist box at the very start of an item's text (\G: matched where the <li> tag ends), with its space.
    private static readonly Regex LeadingBox = new(@"\G\s*([☐☑]) ?", RegexOptions.Compiled);

    /// <summary>The deepest sub-level the editor marks (<c>ql-indent-8</c>); anything below it rides at that level.</summary>
    private const int MaxIndent = 8;

    // The style map below turns one "CodeBlock" Word paragraph into one <div class="ql-code-block">; this regex then
    // gathers a run of consecutive ones back into the single <div class="ql-code-block-container"> the editor expects
    // (see Export.cs's MarkQuillCodeBlocks for the matching outward conversion).
    private static readonly Regex CodeBlockRun = new(
        """(?:<div class=["']ql-code-block["']>.*?</div>)(?:\s*<div class=["']ql-code-block["']>.*?</div>)*""",
        RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Dictionary<string, string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/png"] = ".png", ["image/jpeg"] = ".jpg", ["image/gif"] = ".gif", ["image/bmp"] = ".bmp",
        ["image/webp"] = ".webp", ["image/svg+xml"] = ".svg",
    };

    /// <summary>Read a .docx, or the zip an export makes, into values for the Create form. Nothing is saved except the
    /// media files it carries (images, thumbnail, featured video and captions), which follow the normal upload rules.
    /// Throws <see cref="InvalidOperationException"/> with a message for the person when the file can't be used.</summary>
    public async Task<ImportResult> ImportAsync(string type, IFormFile? file, CancellationToken ct = default)
    {
        var spec = SpecFor(type);
        var extension = CheckUpload(file);
        var values = new Dictionary<string, string?>();
        var notes = new List<string>();

        await using var upload = file!.OpenReadStream();
        if (extension == ".docx")
        {
            await ReadDocumentAsync(spec, await CopyAsync(upload, ct), values, notes, ct);
        }
        else
        {
            using var zip = OpenZip(upload);
            var docEntry = zip.Entries.FirstOrDefault(e => e.FullName.Equals(DocumentName, StringComparison.OrdinalIgnoreCase))
                ?? zip.Entries.FirstOrDefault(e => !e.FullName.Contains('/') && e.Name.EndsWith(".docx", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"This zip has no {DocumentName}. Use the zip made by Export, or import the Word file itself.");
            await using (var docStream = docEntry.Open())
                await ReadDocumentAsync(spec, await CopyAsync(docStream, ct), values, notes, ct);
            ReadMedia(zip, spec, values, notes);
        }
        return new ImportResult(values, notes);
    }

    /// <summary>Is this something we can read? Returns its lower-case extension, or throws with what to do instead.</summary>
    private static string CheckUpload(IFormFile? file)
    {
        if (file is null || file.Length == 0) throw new InvalidOperationException("Choose a .docx or .zip file to import.");
        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (extension == ".doc")
            throw new InvalidOperationException("That is an old .doc file. In Word choose File → Save As → Word Document (.docx) and import that.");
        if (extension is not (".docx" or ".zip"))
            throw new InvalidOperationException("Import a .docx file, or the .zip made by Export.");
        if (file.Length > FileStorageService.MaxBytes)
            throw new InvalidOperationException($"The file is over the {FileStorageService.MaxBytes / (1024 * 1024)} MB limit.");
        return extension;
    }

    private static ZipArchive OpenZip(Stream upload)
    {
        try
        {
            var zip = new ZipArchive(upload, ZipArchiveMode.Read, leaveOpen: true);
            if (zip.Entries.Count > MaxZipEntries || zip.Entries.Sum(e => e.Length) > MaxZipBytes)
                throw new InvalidOperationException("That zip is too large to import.");
            return zip;
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
        {
            throw new InvalidOperationException("That file is not a valid zip.");
        }
    }

    private static async Task<byte[]> CopyAsync(Stream source, CancellationToken ct)
    {
        using var copy = new MemoryStream();
        await source.CopyToAsync(copy, ct);
        return copy.ToArray();
    }

    // ---------------------------------------------------------------- the Word file

    private async Task ReadDocumentAsync(TransferSpec spec, byte[] docx, Dictionary<string, string?> values, List<string> notes, CancellationToken ct)
    {
        var table = ReadFieldTable(docx);
        if (table.TryGetValue("Type", out var fileType) && !fileType.Equals(spec.Type, StringComparison.OrdinalIgnoreCase))
        {
            var theirs = Specs.TryGetValue(fileType, out var other) ? other.Noun : fileType;
            throw new InvalidOperationException($"This file is a {theirs}, not a {spec.Noun}. Import it from the {theirs} page.");
        }

        var html = ConvertToHtml(docx, notes);
        if (table.Count > 0) html = FirstTable.Replace(html, "", 1);

        await ReadFieldsAsync(spec, table, values, notes, ct);
        var sections = SplitSections(html);
        if (!ReadSections(spec, sections, values))
            ReadPlainDocument(spec, html, values, table.Count > 0);
    }

    /// <summary>The label/value rows of the first table, which is where an export puts the fields. Empty for a plain Word file.</summary>
    private static Dictionary<string, string> ReadFieldTable(byte[] docx)
    {
        WordprocessingDocument doc;
        try { doc = WordprocessingDocument.Open(new MemoryStream(docx), false); }
        catch (Exception ex) when (ex is FileFormatException or OpenXmlPackageException or InvalidDataException or ArgumentException)
        {
            throw new InvalidOperationException("That Word file is damaged or is not a .docx. Open it in Word, save it again as a .docx and import that.");
        }
        using var _ = doc;
        var rows = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var table = doc.MainDocumentPart?.Document?.Body?.Elements<Table>().FirstOrDefault();
        if (table is null) return rows;
        foreach (var row in table.Elements<TableRow>())
        {
            var cells = row.Elements<TableCell>().ToList();
            if (cells.Count < 2) continue;
            var label = TextOf(cells[0]).Trim();
            if (label.Length > 0) rows[label] = TextOf(cells[1]).Trim();
        }
        return rows;
    }

    /// <summary>Plain text of a cell, keeping line breaks.</summary>
    private static string TextOf(OpenXmlElement element)
    {
        var text = new StringBuilder();
        foreach (var node in element.Descendants())
        {
            switch (node)
            {
                case Text t: text.Append(t.Text); break;
                case Break: text.Append('\n'); break;
                case TabChar: text.Append('\t'); break;
                case Paragraph when text.Length > 0 && text[^1] != '\n': text.Append('\n'); break;
            }
        }
        return text.ToString();
    }

    private string ConvertToHtml(byte[] docx, List<string> notes)
    {
        // Inline code: our export's "Code" style, and Word's own "HTML Code" (text pasted from a web page).
        // CodeBlock/Callout: our export's paragraph styles for a code block and a callout — mapped back to the
        // editor's own markup (:fresh keeps each Word paragraph its own element instead of merging adjacent ones).
        var converter = new Mammoth.DocumentConverter()
            .AddStyleMap($"r[style-name='{CodeStyle}'] => code")
            .AddStyleMap("r[style-name='HTML Code'] => code")
            .AddStyleMap($"p[style-name='{CodeBlockStyle}'] => div.ql-code-block:fresh")
            .AddStyleMap($"p[style-name='{CalloutStyle}'] => div.kb-callout:fresh")
            .ImageConverter(image => StoreImage(image, notes));
        using var stream = new MemoryStream(docx);
        var result = converter.ConvertToHtml(stream);
        foreach (var warning in result.Warnings.Distinct().Take(5)) notes.Add($"Word: {warning}");
        return MarkLists(WrapCodeBlocks(EmptyImage.Replace(result.Value, "")));
    }

    /// <summary>Wrap a run of consecutive &lt;div class="ql-code-block"&gt; paragraphs (one per Word line) back
    /// into the single &lt;div class="ql-code-block-container"&gt; the editor's code-block format expects.</summary>
    private static string WrapCodeBlocks(string html) =>
        CodeBlockRun.Replace(html, m => $"<div class=\"ql-code-block-container\">{m.Value}</div>");

    /// <summary>Rewrite the converter's plain, possibly nested &lt;ul&gt;/&lt;ol&gt; lists into our stored shape — one
    /// flat &lt;ol&gt; whose items carry <c>data-list="bullet"</c> or <c>"ordered"</c>, and <c>class="ql-indent-N"</c>
    /// for an item that was nested N lists deep — so a bullet list keeps its marker and a sub-level keeps its indent.</summary>
    private static string MarkLists(string html)
    {
        var text = new StringBuilder();
        var kinds = new Stack<string>(); // the kind of each list currently open, innermost on top
        var parentsClosed = 0;           // </li> tags to drop: the item a nested list hung under ended where it began
        var read = 0;
        foreach (Match tag in ListTag.Matches(html))
        {
            text.Append(html, read, tag.Index - read);
            read = tag.Index + tag.Length;
            var closing = tag.Groups[1].Value.Length > 0;
            var attributes = tag.Groups[3].Value;
            if (tag.Groups[2].Value.Equals("li", StringComparison.OrdinalIgnoreCase))
            {
                if (closing && parentsClosed > 0) parentsClosed--;
                else if (closing || attributes.Contains("data-list")) text.Append(tag.Value);
                else
                {
                    // An item that opens with a box is a checklist item (Export writes it that way): the box becomes
                    // the marker again and leaves the text.
                    var box = LeadingBox.Match(html, read);
                    var kind = !box.Success ? (kinds.Count > 0 ? kinds.Peek() : "ordered")
                        : box.Groups[1].Value[0] == CheckedBox ? "checked" : "unchecked";
                    if (box.Success) read = box.Index + box.Length;
                    text.Append($"<li data-list=\"{kind}\"{IndentClassFor(kinds.Count - 1)}>");
                }
            }
            else if (!closing)
            {
                // A nested list opens inside its parent item; flattened, that item ends where the sub-level begins.
                text.Append(kinds.Count == 0 ? "<ol>" : "</li>");
                kinds.Push(tag.Groups[2].Value.Equals("ul", StringComparison.OrdinalIgnoreCase) ? "bullet" : "ordered");
            }
            else
            {
                if (kinds.Count > 0) kinds.Pop();
                if (kinds.Count == 0) text.Append("</ol>"); else parentsClosed++;
            }
        }
        return text.Append(html, read, html.Length - read).ToString();
    }

    /// <summary>The editor's indent class for an item nested <paramref name="level"/> lists below the top one.</summary>
    private static string IndentClassFor(int level) =>
        level <= 0 ? "" : $" class=\"ql-indent-{Math.Min(level, MaxIndent)}\"";

    /// <summary>Keep an image from the Word file as an upload; a type we don't store is left out and noted.</summary>
    private IDictionary<string, string> StoreImage(Mammoth.IImage image, List<string> notes)
    {
        if (!ImageExtensions.TryGetValue(image.ContentType, out var extension))
        {
            notes.Add($"An image of type {image.ContentType} was left out.");
            return new Dictionary<string, string> { ["src"] = "" };
        }
        try
        {
            using var data = image.GetStream();
            return new Dictionary<string, string> { ["src"] = _storage.Save(data, "image" + extension).Url };
        }
        catch (InvalidOperationException ex)
        {
            notes.Add($"An image was left out: {ex.Message}");
            return new Dictionary<string, string> { ["src"] = "" };
        }
    }
}
