namespace ITKnowledgeBase.Models;

/// <summary>A page that can lead with a featured video — a Project or a Newcomer step. The video is
/// an upload under /media or an external https link (Stream, SharePoint, YouTube); the captions are
/// an uploaded WebVTT file, and the transcript is plain text derived from them on save (by
/// <see cref="ITKnowledgeBase.Services.FeaturedVideoService"/>) so search can match what is said.
/// <c>Pages/Shared/_FeaturedVideo.cshtml</c> shows it; <c>_FeaturedVideoEditor.cshtml</c> edits it.</summary>
public interface IFeaturedVideo
{
    string? VideoUrl { get; set; }
    string? VideoCaptionsUrl { get; set; }
    string? VideoTranscript { get; set; }
    int? VideoDurationSeconds { get; set; }
}
