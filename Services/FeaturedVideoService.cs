using System.Net;
using System.Text.RegularExpressions;
using ITKnowledgeBase.Models;

namespace ITKnowledgeBase.Services;

/// <summary>
/// Owns the featured-video fields of a Project or Newcomer step (<see cref="IFeaturedVideo"/>):
/// <see cref="Prepare"/> checks what an editor submitted and derives the plain-text transcript from
/// the uploaded WebVTT captions, so the Create handler, the Edit apply path, the Newcomer Manage
/// page and the v1 API all store the same thing. The page shows the transcript and search matches it.
/// </summary>
public class FeaturedVideoService
{
    private readonly FileStorageService _storage;
    public FeaturedVideoService(FileStorageService storage) => _storage = storage;

    /// <summary>Tidy and validate the submitted video, then (re)compute the transcript from the
    /// captions file. No video clears captions, transcript and duration with it. A link that is not
    /// an upload or an http(s) address, or captions that are not an uploaded .vtt, throw
    /// <see cref="InvalidOperationException"/> for the caller to show.</summary>
    public void Prepare(IFeaturedVideo item)
    {
        item.VideoUrl = Blank(item.VideoUrl);
        item.VideoCaptionsUrl = Blank(item.VideoCaptionsUrl);
        if (item.VideoUrl is null)
        {
            item.VideoCaptionsUrl = null;
            item.VideoTranscript = null;
            item.VideoDurationSeconds = null;
            return;
        }
        if (!IsUploaded(item.VideoUrl) && !IsWebLink(item.VideoUrl))
            throw new InvalidOperationException("The featured video must be an uploaded file or an http(s) link.");
        if (item.VideoCaptionsUrl is not null
            && !(IsUploaded(item.VideoCaptionsUrl) && item.VideoCaptionsUrl.EndsWith(".vtt", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Captions must be an uploaded WebVTT (.vtt) file.");
        if (item.VideoDurationSeconds is <= 0) item.VideoDurationSeconds = null;
        item.VideoTranscript = TranscriptFor(item.VideoCaptionsUrl);
    }

    /// <summary>The transcript of an uploaded captions file, or null when there is none to read.</summary>
    public string? TranscriptFor(string? captionsUrl)
    {
        if (string.IsNullOrWhiteSpace(captionsUrl) || !IsUploaded(captionsUrl)) return null;
        var path = _storage.LocalPath(captionsUrl);
        return File.Exists(path) ? TranscriptFromVtt(File.ReadAllText(path)) : null;
    }

    private static readonly Regex BlockSplit = new(@"\n[ \t]*\n", RegexOptions.Compiled);
    private static readonly Regex Tag = new("<[^>]*>", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    /// <summary>The spoken text of a WebVTT file as one paragraph: the header and NOTE/STYLE/REGION
    /// blocks, cue numbers and timings and markup tags are dropped, entities decoded, and a line
    /// repeated by the next cue (rolling captions) kept once. Null when nothing is said.</summary>
    public static string? TranscriptFromVtt(string? vtt)
    {
        if (string.IsNullOrWhiteSpace(vtt)) return null;
        var text = vtt.TrimStart('﻿').Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = new List<string>();
        foreach (var block in BlockSplit.Split(text))
        {
            var rows = block.Split('\n');
            // A cue is the only block with a timing line; anything before it is the cue's id.
            var timing = Array.FindIndex(rows, r => r.Contains("-->"));
            if (timing < 0) continue;
            foreach (var row in rows.Skip(timing + 1))
            {
                var spoken = Spaces.Replace(WebUtility.HtmlDecode(Tag.Replace(row, "")), " ").Trim();
                if (spoken.Length > 0 && (lines.Count == 0 || lines[^1] != spoken)) lines.Add(spoken);
            }
        }
        return lines.Count == 0 ? null : string.Join(" ", lines);
    }

    /// <summary>A file stored by <see cref="FileStorageService"/> (served under /media).</summary>
    public static bool IsUploaded(string? url) => url?.StartsWith("/media/", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>"m:ss" (or "h:mm:ss") for a card badge; null when the length is unknown.</summary>
    public static string? FormatDuration(int? seconds)
    {
        if (seconds is not > 0) return null;
        var t = TimeSpan.FromSeconds(seconds.Value);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{t.Minutes}:{t:ss}";
    }

    private static bool IsWebLink(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
