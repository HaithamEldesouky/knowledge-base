using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using HtmlToOpenXml;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

public sealed partial class ArticleTransferService
{
    /// <summary>A file that goes into the zip: its name inside the zip and where it sits on disk.</summary>
    private sealed record MediaFile(string EntryName, string LocalPath);

    private static readonly Regex ImgTag = new(@"<img\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex VideoTag = new(@"<(video|iframe|audio)\b[^>]*>.*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex SrcAttr = new("""\bsrc\s*=\s*["']([^"']*)["']""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex PreOrCode = new(@"<pre\b.*?</pre>|<code\b[^>]*>(.*?)</code>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex CodeTag = new(@"</?code\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // A Quill code block is a <div class="ql-code-block-container"> wrapping one <div class="ql-code-block"> per line,
    // rather than the <pre>/<code> shape handled above — recognized separately, then fed into the same CodeBlock path.
    private static readonly Regex QuillCodeBlockContainer = new(
        """<div\b[^>]*\bclass\s*=\s*["'][^"']*\bql-code-block-container\b[^"']*["'][^>]*>((?:\s*<div\b[^>]*\bql-code-block\b[^>]*>.*?</div>\s*)+)</div>""",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex QuillCodeBlockLine = new(
        @"<div\b[^>]*\bql-code-block\b[^>]*>(.*?)</div>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>The character style inline code is given in the Word file; import maps it back to &lt;code&gt;.</summary>
    private const string CodeStyle = "Code";

    /// <summary>The paragraph styles a code block and a callout get in the Word file, so import can tell them apart.</summary>
    private const string CodeBlockStyle = "CodeBlock";
    private const string CalloutStyle = "Callout";
    private static readonly Regex PreOpen = new(@"<pre\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex CalloutOpen = new("""<div\b[^>]*\bclass\s*=\s*["'][^"']*\bkb-callout\b[^"']*["'][^>]*>""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // Pictures Word can embed; anything else (svg, webp) becomes a note instead.
    private static readonly Dictionary<string, string> ImageMimes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".gif"] = "image/gif", [".bmp"] = "image/bmp",
    };

    /// <summary>Export one article as a zip (<c>article.docx</c> + <c>media/</c>), or null when it doesn't exist or the
    /// caller can't see it (a draft that isn't theirs). The name to save it under comes with it.</summary>
    public async Task<(byte[] Bytes, string FileName)?> ExportAsync(string type, int id, CancellationToken ct = default)
    {
        var spec = SpecFor(type);
        var item = await _db.FindItemAsync(type, id, ct);
        if (item is null) return null;

        var media = new List<MediaFile>();
        var html = await BuildHtmlAsync(spec, item, media, ct);
        AddUpload(media, item.ThumbnailUrl, "media/thumbnail");
        if (item is IFeaturedVideo video)
        {
            AddUpload(media, video.VideoUrl, "media/featured-video");
            AddUpload(media, video.VideoCaptionsUrl, "media/captions");
        }
        await AddAttachmentsAsync(media, type, id, ct);

        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var docEntry = zip.CreateEntry(DocumentName, CompressionLevel.Optimal).Open())
                docEntry.Write(BuildDocx(html));
            foreach (var file in media)
            {
                // Videos and archives are already compressed; don't spend time on them.
                using var from = File.OpenRead(file.LocalPath);
                using var to = zip.CreateEntry(file.EntryName, CompressionLevel.NoCompression).Open();
                await from.CopyToAsync(to, ct);
            }
        }
        return (buffer.ToArray(), $"{Slug(ContentTypes.CardFields(item).Title)}.zip");
    }

    /// <summary>The whole document as HTML: the field table, then each section under its heading. Anything the Word file
    /// can't hold (an uploaded video) is added to <paramref name="media"/> so it travels in the zip instead.</summary>
    private async Task<string> BuildHtmlAsync(TransferSpec spec, IContentItem item, List<MediaFile> media, CancellationToken ct)
    {
        var html = new StringBuilder("<table border=\"1\" cellpadding=\"4\">");
        Row(html, "Type", spec.Type);
        foreach (var field in spec.Fields)
            Row(html, field.Label, await FieldTextAsync(item, field, ct));
        html.Append("</table>");

        foreach (var section in spec.Sections)
        {
            var value = Prop(item, section.Property).GetValue(item) as string;
            html.Append("<h1>").Append(WebUtility.HtmlEncode(section.Heading)).Append("</h1>")
                .Append(section.IsCode ? CodeHtml(value) : PrepareBody(value, media));
        }
        return html.ToString();
    }

    private static void Row(StringBuilder html, string label, string? value) =>
        html.Append("<tr><td><b>").Append(WebUtility.HtmlEncode(label)).Append("</b></td><td>")
            .Append(WebUtility.HtmlEncode(value ?? "").Replace("\n", "<br>")).Append("</td></tr>");

    /// <summary>A field as the person reads it: an owner as "Name (login)", a related item by its title, N/A as N/A.</summary>
    private async Task<string?> FieldTextAsync(IContentItem item, TransferField field, CancellationToken ct)
    {
        var raw = Prop(item, field.Property).GetValue(item);
        switch (field.Kind)
        {
            case TransferKind.Owner:
                var owner = raw as string;
                return OwnerRef.HasOwner(owner) ? $"{await OwnerRef.DisplayAsync(_db, owner, ct)} ({owner})" : OwnerRef.NA;
            case TransferKind.Project:
                return raw is int projectId ? await _db.ResolveTitleAsync("Project", projectId, ignoreFilters: true, ct: ct) : null;
            case TransferKind.Solution:
                return raw is int solutionId ? await _db.ResolveTitleAsync("Solution", solutionId, ignoreFilters: true, ct: ct) : null;
            case TransferKind.Text when field.Property == nameof(IContentItem.ThumbnailUrl):
                // An uploaded cover travels in media/; only a built-in picture is written into the document.
                return FileStorageService.IsBuiltInImage(raw as string) ? (string)raw! : null;
            default:
                // An uploaded featured video travels in media/; only an external link is written into the document.
                var text = raw?.ToString();
                return text is not null && text.StartsWith(FileStorageService.MediaPrefix) ? null : text;
        }
    }

    /// <summary>Make a body fit Word: embed the pictures Word can hold, replace videos by a note (an uploaded
    /// video file goes in the zip), and mark inline code so it keeps its look.</summary>
    private string PrepareBody(string? html, List<MediaFile> media)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        html = MarkCallouts(MarkCode(MarkBulletLists(html)));
        html = VideoTag.Replace(html, m =>
        {
            var src = SourceOf(m.Value);
            AddUpload(media, src, $"media/inline/{Path.GetFileName(src)}", keepName: true);
            return $"<p><i>[Video: {WebUtility.HtmlEncode(src)}]</i></p>";
        });
        return ImgTag.Replace(html, m =>
        {
            var src = SourceOf(m.Value);
            if (src.StartsWith("data:")) return m.Value;
            if (ImageMimes.TryGetValue(Path.GetExtension(src), out var mime) && ReadUpload(src) is { } bytes)
                return $"<img src=\"data:{mime};base64,{Convert.ToBase64String(bytes)}\" />";
            return $"<p><i>[Image: {WebUtility.HtmlEncode(Path.GetFileName(src))}]</i></p>";
        });
    }

    /// <summary>Inline &lt;code&gt; becomes a span in the "Code" character style (the converter writes a bare
    /// &lt;code&gt; as plain text). A &lt;pre&gt; block keeps its lines: the converter drops line breaks inside any
    /// element nested in a &lt;pre&gt;, so a &lt;code&gt; wrapper there is removed instead. A Quill code-block
    /// container becomes one &lt;pre&gt; per line first, so it rides the same path.</summary>
    private static string MarkCode(string html) =>
        PreOrCode.Replace(MarkQuillCodeBlocks(html), m => m.Groups[1].Success
            ? $"<span class=\"{CodeStyle}\">{m.Groups[1].Value}</span>"
            : PreOpen.Replace(CodeTag.Replace(m.Value, ""), $"<pre class=\"{CodeBlockStyle}\">", 1));

    /// <summary>One Word paragraph per &lt;div class="ql-code-block"&gt; line: each becomes its own
    /// &lt;pre class="CodeBlock"&gt;, in the CodeBlock style (same as a plain &lt;pre&gt;/&lt;code&gt; block).</summary>
    private static string MarkQuillCodeBlocks(string html) =>
        QuillCodeBlockContainer.Replace(html, m => string.Concat(
            QuillCodeBlockLine.Matches(m.Groups[1].Value)
                .Select(line => $"<pre class=\"{CodeBlockStyle}\">{line.Groups[1].Value}</pre>")));

    /// <summary>A callout (<c>&lt;div class="kb-callout …"&gt;</c>) is written in the "Callout" paragraph style.</summary>
    private static string MarkCallouts(string html) =>
        CalloutOpen.Replace(html, $"<div class=\"{CalloutStyle}\">");

    private static string SourceOf(string tag) => SrcAttr.Match(tag) is { Success: true } m ? m.Groups[1].Value : "";

    private static string CodeHtml(string? code) =>
        $"<pre class=\"{CodeBlockStyle}\">" + WebUtility.HtmlEncode(code ?? "") + "</pre>";

    /// <summary>The Word file for this HTML. Built in memory: the package needs a stream it can read back as well as write.</summary>
    private static byte[] BuildDocx(string html)
    {
        using var buffer = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(buffer, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new Document(new Body());
            AddCodeStyle(main); // first: the converter applies a class only when a style of that name already exists
            // Every separate <ol> starts at 1, as it does on the page. The converter continues an <ol>'s
            // numbering from an earlier one by default, which after a bulleted list ran two numbered
            // lists together (1, 2, 3, 4) in Word.
            foreach (var element in new HtmlConverter(main) { ContinueNumbering = false }.Parse(html))
                main.Document.Body!.Append(element);
            MatchPageListMarkers(main);
            main.Document.Save();
        }
        return buffer.ToArray();
    }

    private static void AddCodeStyle(MainDocumentPart main)
    {
        var styles = main.AddNewPart<StyleDefinitionsPart>();
        styles.Styles = new Styles(
            new Style(
                new StyleName { Val = CodeStyle },
                new StyleRunProperties(new RunFonts { Ascii = "Consolas", HighAnsi = "Consolas", ComplexScript = "Consolas" }))
            { Type = StyleValues.Character, StyleId = CodeStyle, CustomStyle = true },
            new Style(
                new StyleName { Val = CodeBlockStyle },
                new StyleRunProperties(new RunFonts { Ascii = "Consolas", HighAnsi = "Consolas", ComplexScript = "Consolas" }))
            { Type = StyleValues.Paragraph, StyleId = CodeBlockStyle, CustomStyle = true },
            new Style(
                new StyleName { Val = CalloutStyle },
                new StyleParagraphProperties(new Indentation { Left = "284" }))
            { Type = StyleValues.Paragraph, StyleId = CalloutStyle, CustomStyle = true });
        styles.Styles.Save();
    }

    /// <summary>Queue one of our own uploads for the zip. An external link, or an upload whose file has gone, is skipped.
    /// <paramref name="entry"/> is the name inside the zip, to which the file's extension is added unless
    /// <paramref name="keepName"/> says it already carries one.</summary>
    private void AddUpload(List<MediaFile> media, string? url, string entry, bool keepName = false)
    {
        var path = LocalUpload(url);
        if (path is null) return;
        media.Add(new MediaFile(keepName ? entry : entry + Path.GetExtension(path).ToLowerInvariant(), path));
    }

    private async Task AddAttachmentsAsync(List<MediaFile> media, string type, int id, CancellationToken ct)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in await _db.Attachments.Where(x => x.OwnerType == type && x.OwnerId == id).OrderBy(x => x.FileName).ToListAsync(ct))
        {
            var name = SafeName(a.FileName);
            while (!taken.Add(name)) name = "_" + name;
            AddUpload(media, a.Url, $"media/attachments/{name}", keepName: true);
        }
    }

    /// <summary>The file on disk behind one of our /media URLs, or null for anything else or a missing file.</summary>
    private string? LocalUpload(string? url)
    {
        if (string.IsNullOrEmpty(url) || !url.StartsWith(FileStorageService.MediaPrefix)) return null;
        var path = _storage.LocalPath(url);
        return File.Exists(path) ? path : null;
    }

    private byte[]? ReadUpload(string url) => LocalUpload(url) is { } path ? File.ReadAllBytes(path) : null;

    private static string SafeName(string fileName)
    {
        var name = Path.GetFileName(fileName);
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "file" : name;
    }

    private static string Slug(string title)
    {
        var slug = Regex.Replace(title.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        return slug.Length == 0 ? "article" : slug.Length > 60 ? slug[..60].TrimEnd('-') : slug;
    }
}
