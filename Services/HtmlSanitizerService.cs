using AngleSharp.Dom;
using Ganss.Xss;

namespace ITKnowledgeBase.Services;

/// <summary>
/// Sanitizes rich-text HTML from the editor before it is stored, stripping
/// scripts/handlers (defends against stored XSS) while keeping the formatting,
/// images, uploaded videos, callouts and tables the editor produces.
/// </summary>
public partial class HtmlSanitizerService
{
    private readonly HtmlSanitizer _sanitizer;

    public HtmlSanitizerService()
    {
        _sanitizer = new HtmlSanitizer();

        // Tags the editor emits that aren't in the default allow-list.
        _sanitizer.AllowedTags.Add("video");
        _sanitizer.AllowedTags.Add("source");

        // Attributes needed by media, tables and Quill/callout formatting.
        _sanitizer.AllowedAttributes.Add("controls");
        _sanitizer.AllowedAttributes.Add("preload");
        _sanitizer.AllowedAttributes.Add("class");
        _sanitizer.AllowedAttributes.Add("colspan");
        _sanitizer.AllowedAttributes.Add("rowspan");
        _sanitizer.AllowedAttributes.Add("data-list"); // Quill list type: bullet / ordered / checked

        // Relative /media URLs and the usual web schemes.
        _sanitizer.AllowedSchemes.Add("data"); // pasted inline images, if any

        // Quill inline colours use style="color/background".
        _sanitizer.AllowedCssProperties.Add("color");
        _sanitizer.AllowedCssProperties.Add("background-color");
        _sanitizer.AllowedCssProperties.Add("text-align");

        // Drop the table editor's transient "focused cell" marker so a saved item
        // doesn't show whichever cell happened to have focus at save time.
        _sanitizer.PostProcessNode += (_, e) =>
        {
            if (e.Node is IElement el && el.ClassList.Contains("ql-cell-focused"))
                el.ClassList.Remove("ql-cell-focused");
        };
    }

    public string? Sanitize(string? html) =>
        string.IsNullOrWhiteSpace(html) ? html : _sanitizer.Sanitize(html);

    /// <summary>Reduce input to plain text for a field that is never rendered as markup —
    /// a card's title or its one-line description. Markup is dropped, not escaped.</summary>
    public static string? PlainText(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return input;
        var stripped = TagRegex().Replace(input, " ");
        return WhitespaceRegex().Replace(System.Net.WebUtility.HtmlDecode(stripped), " ").Trim();
    }

    [System.Text.RegularExpressions.GeneratedRegex("<[^>]*>")]
    private static partial System.Text.RegularExpressions.Regex TagRegex();

    [System.Text.RegularExpressions.GeneratedRegex(@"\s+")]
    private static partial System.Text.RegularExpressions.Regex WhitespaceRegex();
}
