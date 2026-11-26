using System.Net;
using System.Text.RegularExpressions;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

public sealed partial class ArticleTransferService
{
    private static readonly Regex Heading1 = new(@"<h1>(.*?)</h1>", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex LeadingTitle = new(@"^\s*<h[1-6]>(.*?)</h[1-6]>", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Tag = new("<[^>]*>", RegexOptions.Compiled);

    private async Task ReadFieldsAsync(TransferSpec spec, Dictionary<string, string> table, Dictionary<string, string?> values, List<string> notes, CancellationToken ct)
    {
        foreach (var field in spec.Fields)
        {
            if (!table.TryGetValue(field.Label, out var text) || string.IsNullOrWhiteSpace(text)) continue;
            text = text.Trim();
            var value = field.Kind switch
            {
                TransferKind.Owner => await FindOwnerAsync(text, notes, ct),
                TransferKind.Project => await FindIdAsync("Project", text, notes, ct),
                TransferKind.Solution => await FindIdAsync("Solution", text, notes, ct),
                _ when field.Property == "VideoUrl" && !IsWebAddress(text) => NoteAndSkip("The featured video link was not a web address, so it was left out.", notes),
                _ when field.Property == nameof(IContentItem.ThumbnailUrl) && !FileStorageService.IsBuiltInImage(text)
                    => NoteAndSkip("The cover image was not one of the site's built-in pictures, so it was left out.", notes),
                _ => text,
            };
            if (value is not null) values[field.Property] = value;
        }
    }

    private static string? NoteAndSkip(string note, List<string> notes)
    {
        notes.Add(note);
        return null;
    }

    private static bool IsWebAddress(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

    /// <summary>"Name (login)", a login or a display name → the login; N/A stays N/A; anyone else is noted and left blank.</summary>
    private async Task<string?> FindOwnerAsync(string text, List<string> notes, CancellationToken ct)
    {
        if (text.Equals(OwnerRef.NA, StringComparison.OrdinalIgnoreCase)) return OwnerRef.NA;
        var inBrackets = Regex.Match(text, @"\(([^()]+)\)\s*$");
        var wanted = (inBrackets.Success ? inBrackets.Groups[1].Value : text).Trim().ToLower();
        var username = await _db.Users.Where(u => u.Username.ToLower() == wanted || u.DisplayName.ToLower() == wanted)
            .Select(u => u.Username).FirstOrDefaultAsync(ct);
        if (username is null) notes.Add($"Owner “{text}” is not a user here — choose one.");
        return username;
    }

    private async Task<string?> FindIdAsync(string type, string title, List<string> notes, CancellationToken ct)
    {
        var wanted = title.ToLower();
        int? id = type == "Project"
            ? await _db.Projects.Where(p => p.Name.ToLower() == wanted).Select(p => (int?)p.Id).FirstOrDefaultAsync(ct)
            : await _db.Solutions.Where(s => s.Title.ToLower() == wanted).Select(s => (int?)s.Id).FirstOrDefaultAsync(ct);
        if (id is null) notes.Add($"Related {type.ToLower()} “{title}” was not found, so it was left blank.");
        return id?.ToString();
    }

    /// <summary>Split the body at its Heading 1s: the text before the first one, then (heading, content) for each.</summary>
    private static List<(string Heading, string Html)> SplitSections(string html)
    {
        var sections = new List<(string, string)>();
        var matches = Heading1.Matches(html);
        if (matches.Count == 0) return sections;
        for (var i = 0; i < matches.Count; i++)
        {
            var start = matches[i].Index + matches[i].Length;
            var end = i + 1 < matches.Count ? matches[i + 1].Index : html.Length;
            sections.Add((WebUtility.HtmlDecode(Tag.Replace(matches[i].Groups[1].Value, "")).Trim(), html[start..end]));
        }
        return sections;
    }

    /// <summary>Fill the spec's sections from the headings that match. False when none did (a plain Word file).</summary>
    private bool ReadSections(TransferSpec spec, List<(string Heading, string Html)> sections, Dictionary<string, string?> values)
    {
        var found = false;
        foreach (var section in spec.Sections)
        {
            var match = sections.FirstOrDefault(s => s.Heading.Equals(section.Heading, StringComparison.OrdinalIgnoreCase));
            if (match.Heading is null) continue;
            values[section.Property] = section.IsCode ? TextFromHtml(match.Html) : _san.Sanitize(match.Html.Trim());
            found = true;
        }
        return found;
    }

    /// <summary>A Word file that did not come from an export: its first heading or line is the title and the rest is the
    /// main body (the code, for a script), so any document can be started from.</summary>
    private void ReadPlainDocument(TransferSpec spec, string html, Dictionary<string, string?> values, bool hadFieldTable)
    {
        var main = spec.Sections[0];
        if (!hadFieldTable && TakeTitle(ref html) is { } title)
            values[spec.Fields[0].Property] = title;
        values[main.Property] = main.IsCode ? TextFromHtml(html) : _san.Sanitize(html.Trim());
    }

    /// <summary>The leading heading's text (removed from <paramref name="html"/>), if the document opens with one.</summary>
    private static string? TakeTitle(ref string html)
    {
        var match = LeadingTitle.Match(html);
        if (!match.Success) return null;
        html = html[(match.Index + match.Length)..];
        var title = WebUtility.HtmlDecode(Tag.Replace(match.Groups[1].Value, "")).Trim();
        return title.Length == 0 ? null : title;
    }

    private static string TextFromHtml(string html)
    {
        var withBreaks = Regex.Replace(html, @"<br\s*/?>|</p>|</div>|</li>", "\n", RegexOptions.IgnoreCase);
        return WebUtility.HtmlDecode(Tag.Replace(withBreaks, "")).Trim('\n', '\r');
    }
}
