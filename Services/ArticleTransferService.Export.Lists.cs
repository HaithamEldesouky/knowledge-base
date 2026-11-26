using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace ITKnowledgeBase.Services;

/// <summary>Export, lists: the stored Quill lists re-written into the plain lists the Word converter understands,
/// and the Word numbering matched to the page. Split from <c>ArticleTransferService.Export.cs</c> to keep it short.</summary>
public sealed partial class ArticleTransferService
{

    // The editor stores every list as <ol><li data-list="bullet|ordered|checked|unchecked">, even a bullet one, with
    // adjacent lists of different kinds sharing one <ol> and a sub-level marked class="ql-indent-N" on the <li> (see
    // site.css's note by the matching CSS rules) — but the Word converter gives a plain <ol> decimal numbering
    // regardless of data-list, and knows nothing of ql-indent. So the stored shape is rewritten here into the plain
    // <ul>/<ol>, nested per level, that Word understands: see SplitListRuns. Import's MarkLists reads the numbering
    // format and the nesting back, and restores the data-list marker and the indent class.
    // Either edge of an <ol>, so the matching </ol> of a list holding another one is found by counting depth
    // rather than by stopping at the first close (which would cut the outer list in half).
    private static readonly Regex OrderedListEdge = new(@"<ol\b[^>]*>|</ol\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex BulletListItem = new("""<li\b[^>]*\bdata-list\s*=\s*["'](?:bullet|checked|unchecked)["'][^>]*>""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex CheckListItem = new("""<li\b[^>]*\bdata-list\s*=\s*["'](checked|unchecked)["'][^>]*>""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // A checklist item travels to Word as its box followed by its text; Import turns the box back into the marker.
    private const char CheckedBox = '☑', UncheckedBox = '☐';
    private static readonly Regex ListItemTag = new(@"<li\b([^>]*)>(.*?)</li>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex IndentClass = new(@"\bql-indent-(\d+)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex NestedListTag = new(@"<(ul|ol)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Every stored &lt;ol&gt; is re-written into the plain &lt;ul&gt;/&lt;ol&gt; lists the Word converter
    /// understands, by <see cref="SplitListRuns"/>. Each outermost &lt;ol&gt; is taken whole, up to the &lt;/ol&gt;
    /// that matches it, so a list already holding another one is rewritten once instead of being cut at the inner
    /// list's close — which left the tags unbalanced.</summary>
    private static string MarkBulletLists(string html)
    {
        var text = new StringBuilder();
        var read = 0;
        while (read < html.Length)
        {
            var open = OrderedListEdge.Match(html, read);
            if (!open.Success || open.Value.StartsWith("</", StringComparison.Ordinal))
            {
                // No list left, or a stray </ol>: copy the rest, or that tag, and carry on.
                if (!open.Success) break;
                text.Append(html, read, open.Index + open.Length - read);
                read = open.Index + open.Length;
                continue;
            }
            text.Append(html, read, open.Index - read);
            text.Append(SplitListRuns(InnerOfList(html, open.Index + open.Length, out read)));
        }
        return text.Append(html, read, html.Length - read).ToString();
    }

    /// <summary>What sits between an &lt;ol&gt; opened at <paramref name="start"/> and the &lt;/ol&gt; that matches it,
    /// counting the lists opened in between. <paramref name="after"/> comes back as the index past that close tag,
    /// or the end of the text when the list is never closed.</summary>
    private static string InnerOfList(string html, int start, out int after)
    {
        var depth = 1;
        for (var edge = OrderedListEdge.Match(html, start); edge.Success; edge = OrderedListEdge.Match(html, edge.Index + edge.Length))
        {
            depth += edge.Value.StartsWith("</", StringComparison.Ordinal) ? -1 : 1;
            if (depth > 0) continue;
            after = edge.Index + edge.Length;
            return html[start..edge.Index];
        }
        after = html.Length;
        return html[start..];
    }

    /// <summary>The items of one stored &lt;ol&gt;, re-wrapped as a list per run of items of the same kind at the same
    /// indent level: a run of bullet items (<c>data-list="bullet"</c>, or a checklist item, which has no number either)
    /// gets its own &lt;ul&gt;, a run of anything else its own &lt;ol&gt; — which is what restarts the numbering at 1
    /// after a bullet run — and a deeper run (<c>class="ql-indent-N"</c>) becomes a list nested in the item above it,
    /// which is what gives Word its own numbering per sub-level. A list that already holds a nested &lt;ul&gt;/&lt;ol&gt;
    /// is wrapped whole, as before, since the item scan below reads one flat level — in the kind its own first item
    /// asks for, so a nested ordered list stays ordered.</summary>
    private static string SplitListRuns(string inner)
    {
        var items = ListItemTag.Matches(inner);
        if (items.Count == 0 || NestedListTag.IsMatch(inner))
            return WholeList(inner, items.Count == 0 || BulletListItem.IsMatch($"<li{items[0].Groups[1].Value}>"));

        var html = new StringBuilder();
        var open = new Stack<(int Level, ListKind Kind)>(); // the lists currently open, innermost on top
        foreach (Match item in items)
        {
            var level = IndentOf(item.Groups[1].Value);
            var check = CheckListItem.Match($"<li{item.Groups[1].Value}>");
            var kind = check.Success ? ListKind.Check
                : BulletListItem.IsMatch($"<li{item.Groups[1].Value}>") ? ListKind.Bullet : ListKind.Ordered;
            while (open.Count > 0 && open.Peek().Level > level) html.Append("</li>").Append(CloseList(open.Pop()));
            if (open.Count > 0 && open.Peek().Level == level)
            {
                html.Append("</li>"); // the item before this one, at the same level, ends here
                if (open.Peek().Kind != kind) html.Append(CloseList(open.Pop()));
            }
            // Deeper than the item above, or a new run: a list opens, nested inside the item left open above it.
            if (open.Count == 0 || open.Peek().Level != level)
            {
                html.Append(OpenList(kind));
                open.Push((level, kind));
            }
            html.Append("<li>");
            if (check.Success) html.Append(check.Groups[1].Value.Equals("checked", StringComparison.OrdinalIgnoreCase) ? CheckedBox : UncheckedBox).Append(' ');
            html.Append(item.Groups[2].Value);
        }
        while (open.Count > 0) html.Append("</li>").Append(CloseList(open.Pop()));
        return html.ToString();
    }

    private enum ListKind { Ordered, Bullet, Check }

    /// <summary>A list opening. Always a plain &lt;ol&gt;/&lt;ul&gt;: the converter's list styles are unreliable (a
    /// list-style-type gives a definition that clashes with another's id; "none" becomes a bullet drawn as the word
    /// "none"), so a sub-level's marker is set afterwards by <see cref="MatchPageListMarkers"/>. A checklist is a
    /// bulleted list whose items carry their ☐/☑ in the text, which Import reads back.</summary>
    private static string OpenList(ListKind kind) => kind == ListKind.Ordered ? "<ol>" : "<ul>";

    /// <summary>Give every numbered level in the Word file the page's marker for that depth (site.css: 1. → a. → i.,
    /// repeating). The converter numbers a sub-level within its parent's list definition, decimal at every depth.</summary>
    private static void MatchPageListMarkers(MainDocumentPart main)
    {
        var numbering = main.NumberingDefinitionsPart?.Numbering;
        if (numbering is null) return;
        foreach (var level in numbering.Elements<AbstractNum>().SelectMany(a => a.Elements<Level>()))
        {
            if (level.NumberingFormat?.Val is not { } format || format.Value == NumberFormatValues.Bullet) continue;
            level.NumberingFormat.Val = ((level.LevelIndex?.Value ?? 0) % 3) switch
            {
                1 => NumberFormatValues.LowerLetter,
                2 => NumberFormatValues.LowerRoman,
                _ => NumberFormatValues.Decimal,
            };
        }
        numbering.Save();
    }

    private static string CloseList((int Level, ListKind Kind) list) => list.Kind == ListKind.Ordered ? "</ol>" : "</ul>";

    /// <summary>A list kept as it stands, in one &lt;ul&gt; or &lt;ol&gt; around all of it.</summary>
    private static string WholeList(string inner, bool bullet) =>
        bullet ? "<ul>" + inner + "</ul>" : "<ol>" + inner + "</ol>";

    /// <summary>The indent level of a stored &lt;li&gt;, from its <c>ql-indent-N</c> class; 0 when it has none.</summary>
    private static int IndentOf(string attributes) =>
        IndentClass.Match(attributes) is { Success: true } m ? int.Parse(m.Groups[1].Value) : 0;
}
