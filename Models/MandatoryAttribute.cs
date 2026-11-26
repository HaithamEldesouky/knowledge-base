using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace ITKnowledgeBase.Models;

/// <summary>
/// Marks a field every content item must have filled in, on top of <c>[Required]</c>: it also refuses
/// an empty rich-text body (the editor posts <c>&lt;p&gt;&lt;br&gt;&lt;/p&gt;</c> when blank) and
/// whitespace. Unlike <c>[Required]</c> it does not touch the database column, so a field that is
/// nullable for old rows can still be mandatory on save. The label tag helper reads it to draw the red *.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class MandatoryAttribute : ValidationAttribute
{
    public MandatoryAttribute() : base("{0} is required.") { }

    public override bool IsValid(object? value) => value is string s && HasContent(s);

    private static readonly Regex Tags = new("<[^>]*>", RegexOptions.Compiled);
    private static readonly Regex Media = new(@"<(img|video|audio|iframe|table)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>True when the text has something in it. Markup counts only if it leaves visible text
    /// or carries an image, video, embed or table.</summary>
    public static bool HasContent(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return false;
        if (Media.IsMatch(html)) return true;
        var text = System.Net.WebUtility.HtmlDecode(Tags.Replace(html, " ")).Replace('\u00a0', ' ');
        return !string.IsNullOrWhiteSpace(text);
    }
}
