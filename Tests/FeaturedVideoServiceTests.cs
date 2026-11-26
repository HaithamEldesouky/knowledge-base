using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

/// <summary>The featured video on a Project or Newcomer step: the transcript derived from WebVTT
/// captions, what an editor may submit, and the duration shown on a card.</summary>
public class FeaturedVideoServiceTests
{
    private const string Vtt = "\uFEFFWEBVTT - walkthrough\r\nKind: captions\r\n\r\n"
        + "NOTE written by the generator\r\n\r\n"
        + "STYLE\r\n::cue { color: yellow }\r\n\r\n"
        + "1\r\n00:00:00.000 --> 00:00:03.500 align:start\r\n<v Narrator>Welcome to <b>SCVMM</b> &amp; Hyper-V.</v>\r\n\r\n"
        + "intro-2\r\n00:00:03.500 --> 00:00:06.000\r\nOpen the console,\r\nthen pick a host.\r\n\r\n"
        + "00:06.000 --> 00:08.000\r\nthen pick a host.\r\n";

    private static (FeaturedVideoService Video, FileStorageService Storage) NewService()
    {
        var storage = new FileStorageService(new TempEnv(), NullLogger<FileStorageService>.Instance);
        return (new FeaturedVideoService(storage), storage);
    }

    /// <summary>Writes a captions file into the upload folder and returns its /media URL.</summary>
    private static string UploadCaptions(FileStorageService storage, string vtt)
    {
        var name = $"{Guid.NewGuid():N}.vtt";
        File.WriteAllText(Path.Combine(storage.UploadRoot, name), vtt);
        return $"/media/{name}";
    }

    [Fact]
    public void TranscriptFromVtt_keeps_only_the_spoken_text()
    {
        var transcript = FeaturedVideoService.TranscriptFromVtt(Vtt);

        Assert.Equal("Welcome to SCVMM & Hyper-V. Open the console, then pick a host.", transcript);
    }

    [Fact]
    public void TranscriptFromVtt_is_null_when_nothing_is_said()
    {
        Assert.Null(FeaturedVideoService.TranscriptFromVtt("WEBVTT\n\nNOTE nothing yet\n"));
        Assert.Null(FeaturedVideoService.TranscriptFromVtt(""));
    }

    [Fact]
    public void Prepare_derives_the_transcript_from_uploaded_captions()
    {
        var (video, storage) = NewService();
        var project = new Project
        {
            Name = "SCVMM", VideoUrl = " /media/abc.mp4 ", VideoCaptionsUrl = UploadCaptions(storage, Vtt),
            VideoDurationSeconds = 192, VideoTranscript = "whatever the form posted"
        };

        video.Prepare(project);

        Assert.Equal("/media/abc.mp4", project.VideoUrl);
        Assert.Equal(192, project.VideoDurationSeconds);
        Assert.StartsWith("Welcome to SCVMM", project.VideoTranscript);
    }

    [Fact]
    public void Prepare_without_a_video_clears_captions_transcript_and_duration()
    {
        var (video, _) = NewService();
        var step = new RoadmapItem
        {
            Title = "Watch the intro", VideoUrl = "", VideoCaptionsUrl = "/media/x.vtt",
            VideoTranscript = "old", VideoDurationSeconds = 60
        };

        video.Prepare(step);

        Assert.Null(step.VideoUrl);
        Assert.Null(step.VideoCaptionsUrl);
        Assert.Null(step.VideoTranscript);
        Assert.Null(step.VideoDurationSeconds);
    }

    [Fact]
    public void Prepare_accepts_an_external_link()
    {
        var (video, _) = NewService();
        var project = new Project { Name = "P", VideoUrl = "https://contoso.sharepoint.com/:v:/s/IT/abc" };

        video.Prepare(project);

        Assert.Equal("https://contoso.sharepoint.com/:v:/s/IT/abc", project.VideoUrl);
        Assert.Null(project.VideoTranscript);
    }

    [Theory]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("intro.mp4", null)]
    [InlineData("/media/a.mp4", "/media/notes.txt")]
    [InlineData("/media/a.mp4", "https://example.com/a.vtt")]
    public void Prepare_rejects_anything_but_an_upload_or_a_web_link(string url, string? captions)
    {
        var (video, _) = NewService();
        var project = new Project { Name = "P", VideoUrl = url, VideoCaptionsUrl = captions };

        Assert.Throws<InvalidOperationException>(() => video.Prepare(project));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(0, null)]
    [InlineData(7, "0:07")]
    [InlineData(192, "3:12")]
    [InlineData(3725, "1:02:05")]
    public void FormatDuration_reads_like_a_video_player(int? seconds, string? expected)
    {
        Assert.Equal(expected, FeaturedVideoService.FormatDuration(seconds));
    }

    [Fact]
    public void Captions_are_an_allowed_upload_kind()
    {
        Assert.Equal("captions", FileStorageService.MediaKindFor(".VTT"));
        Assert.True(FileStorageService.MediaContentTypes().TryGetContentType("x.vtt", out var type));
        Assert.Equal("text/vtt", type);
    }
}
