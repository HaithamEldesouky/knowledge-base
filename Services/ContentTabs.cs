using AngleSharp.Html.Parser;

namespace ITKnowledgeBase.Services;

/// <summary>
/// Turns a long rich-text body into tabs: every top-level <c>&lt;h2&gt;</c> starts a tab named
/// after the heading, and whatever comes before the first one becomes an "Overview" tab. A body
/// with fewer than two headings stays one page (no tabs), so short entries read as before.
/// Authors get tabs just by writing Heading 2 sections in the editor — nothing new to learn.
/// </summary>
public static class ContentTabs
{
    /// <summary>One tab: its label and the HTML under its heading (the heading itself left out).</summary>
    public sealed record Tab(string Title, string Html);

    public const string OverviewTitle = "Overview";

    /// <summary>The tabs for <paramref name="html"/>, or an empty list when it should not be tabbed.</summary>
    public static IReadOnlyList<Tab> Split(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return Array.Empty<Tab>();
        var doc = new HtmlParser().ParseDocument("<body>" + html + "</body>");
        var nodes = doc.Body!.ChildNodes.ToList();
        if (nodes.Count(n => n is AngleSharp.Dom.IElement { LocalName: "h2" }) < 2) return Array.Empty<Tab>();

        var tabs = new List<Tab>();
        string title = OverviewTitle;
        var sb = new System.Text.StringBuilder();
        void Flush()
        {
            var body = sb.ToString();
            // An empty lead-in (nothing before the first heading) makes no Overview tab.
            if (title != OverviewTitle || HasText(body)) tabs.Add(new Tab(title, body));
            sb.Clear();
        }
        foreach (var n in nodes)
        {
            if (n is AngleSharp.Dom.IElement { LocalName: "h2" } h2)
            {
                Flush();
                title = string.IsNullOrWhiteSpace(h2.TextContent) ? "Section" : h2.TextContent.Trim();
            }
            else sb.Append(n is AngleSharp.Dom.IElement e ? e.OuterHtml : System.Net.WebUtility.HtmlEncode(n.TextContent));
        }
        Flush();
        return tabs;
    }

    private static bool HasText(string html)
        => html.Contains("<img", StringComparison.OrdinalIgnoreCase) || html.Contains("<table", StringComparison.OrdinalIgnoreCase)
           || System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", "").Trim().Length > 0;
}
