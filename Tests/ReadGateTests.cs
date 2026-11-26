using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Tests;

/// <summary>#217: a mentor without Read gets a step's media and their own notifications through
/// the Read gate, and a tailored step's files only for a newcomer they mentor. #295: a newcomer a
/// mentor is tracking reaches their own checklist, its step pages and their steps' files without
/// the Read capability — and nothing else in the KB.</summary>
public class ReadGateTests
{
    private static FakeUser MentorOnly(string username = "mia") => new()
    {
        Name = username, Username = username, CanRead = false, CanWrite = false, CanDelete = false, IsMentor = true
    };

    private static FakeUser ReadLess(string username) => new()
    {
        Name = username, Username = username, CanRead = false, CanWrite = false, CanDelete = false
    };

    [Theory]
    [InlineData("/Notifications")]
    [InlineData("/notifications")]
    [InlineData("/api/notifications/read-all")]
    public void Refuses_lets_a_mentor_without_read_reach_their_notifications(string path)
    {
        var mentor = MentorOnly();

        var refused = ReadGate.Refuses(new PathString(path), mentor);

        Assert.False(refused);
    }

    [Theory]
    [InlineData("/media/body.png")]
    [InlineData("/media/clip.mp4")]
    [InlineData("/media/clip.vtt")]
    [InlineData("/media/file.pdf")]
    public async Task RefusesAsync_serves_a_mentor_without_read_media_a_step_uses(string url)
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        await SeedMediaAsync(t);

        var refused = await ReadGate.RefusesAsync(new PathString(url), MentorOnly(), t.Db);

        Assert.False(refused);
    }

    [Fact]
    public async Task RefusesAsync_refuses_a_mentor_without_read_other_media()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        await SeedMediaAsync(t);

        var content = await ReadGate.RefusesAsync(new PathString("/media/solution.png"), MentorOnly(), t.Db);
        var unknown = await ReadGate.RefusesAsync(new PathString("/media/nobody.png"), MentorOnly(), t.Db);

        Assert.True(content);
        Assert.True(unknown);
    }

    [Fact]
    public async Task RefusesAsync_refuses_step_media_to_a_user_with_neither_read_nor_mentor()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        await SeedMediaAsync(t);
        var user = MentorOnly();
        user.IsMentor = false;

        var refused = await ReadGate.RefusesAsync(new PathString("/media/body.png"), user, t.Db);

        Assert.True(refused);
    }

    [Fact]
    public async Task RefusesAsync_refuses_a_content_items_media_pasted_into_a_step()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        t.Db.Solutions.Add(new Solution { Title = "Fix", Category = "X", ContentHtml = "<p><img src=\"/media/secret.png\"></p>" });
        t.Db.Projects.Add(new Project { Name = "P", ThumbnailUrl = "/media/thumb.png" });
        t.Db.Revisions.Add(new Revision { EntityType = "Solution", Title = "Old", SnapshotJson = "{\"ContentHtml\":\"<img src=\\\"/media/old.png\\\">\"}" });
        t.Db.RoadmapItems.Add(new RoadmapItem
        {
            Title = "Pasted", SortOrder = 1, VideoUrl = "/media/thumb.png",
            ContentHtml = "<p><img src=\"/media/secret.png\"><img src=\"/media/old.png\"></p>"
        });
        await t.Db.SaveChangesAsync();

        var body = await ReadGate.RefusesAsync(new PathString("/media/secret.png"), MentorOnly(), t.Db);
        var video = await ReadGate.RefusesAsync(new PathString("/media/thumb.png"), MentorOnly(), t.Db);
        var pastVersion = await ReadGate.RefusesAsync(new PathString("/media/old.png"), MentorOnly(), t.Db);

        Assert.True(body);
        Assert.True(video);
        Assert.True(pastVersion);
    }

    [Fact]
    public async Task RefusesAsync_refuses_a_case_variant_of_a_content_items_media()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        t.Db.Solutions.Add(new Solution { Title = "Fix", Category = "X", ContentHtml = "<p><img src=\"/media/secret.png\"></p>" });
        t.Db.RoadmapItems.Add(new RoadmapItem
        {
            Title = "Pasted", SortOrder = 1, ContentHtml = "<p><img src=\"/media/SECRET.png\"></p>"
        });
        await t.Db.SaveChangesAsync();

        var refused = await ReadGate.RefusesAsync(new PathString("/media/SECRET.png"), MentorOnly(), t.Db);

        Assert.True(refused);
    }

    [Fact]
    public async Task RefusesAsync_serves_a_tailored_steps_media_only_to_its_newcomers_mentor()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        t.Db.MentorAssignments.Add(new MentorAssignment { NewcomerUsername = "nina", MentorUsername = "mia" });
        t.Db.RoadmapItems.Add(new RoadmapItem
        {
            Title = "Nina's extra", SortOrder = 1, NewcomerUsername = "nina", ContentHtml = "<p><img src=\"/media/nina.png\"></p>"
        });
        await t.Db.SaveChangesAsync();

        var asMentor = await ReadGate.RefusesAsync(new PathString("/media/nina.png"), MentorOnly("mia"), t.Db);
        var asOtherMentor = await ReadGate.RefusesAsync(new PathString("/media/nina.png"), MentorOnly("max"), t.Db);

        Assert.False(asMentor);
        Assert.True(asOtherMentor);
    }

    [Fact]
    public async Task DownloadAttachmentAsync_serves_a_tailored_step_file_only_to_its_newcomers_mentor()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        t.Db.MentorAssignments.Add(new MentorAssignment { NewcomerUsername = "nina", MentorUsername = "mia" });
        var step = new RoadmapItem { Title = "Nina's extra", SortOrder = 1, NewcomerUsername = "nina" };
        t.Db.RoadmapItems.Add(step);
        await t.Db.SaveChangesAsync();
        var storage = new FileStorageService(new TempEnv(), NullLogger<FileStorageService>.Instance);
        var url = FileStorageService.MediaPrefix + $"{Guid.NewGuid():N}.txt";
        await File.WriteAllTextAsync(storage.LocalPath(url), "x");
        var att = new Attachment { OwnerType = RoadmapService.OwnerType, OwnerId = step.Id, FileName = "a.txt", Url = url };
        t.Db.Attachments.Add(att);
        await t.Db.SaveChangesAsync();

        var asMentor = await ApiEndpoints.DownloadAttachmentAsync(att.Id, t.Db, storage, MentorOnly("mia"), CancellationToken.None);
        var asOtherMentor = await ApiEndpoints.DownloadAttachmentAsync(att.Id, t.Db, storage, MentorOnly("max"), CancellationToken.None);
        var asNewcomer = await ApiEndpoints.DownloadAttachmentAsync(att.Id, t.Db, storage, FakeUser.Viewer("nina"), CancellationToken.None);
        var asReader = await ApiEndpoints.DownloadAttachmentAsync(att.Id, t.Db, storage, FakeUser.Viewer("Vic"), CancellationToken.None);

        Assert.IsType<PhysicalFileHttpResult>(asMentor);
        Assert.IsType<NotFound>(asOtherMentor);
        Assert.IsType<PhysicalFileHttpResult>(asNewcomer);
        Assert.IsType<NotFound>(asReader);
        File.Delete(storage.LocalPath(url));
    }

    [Theory]
    [InlineData("/GetStarted")]
    [InlineData("/GetStarted/Step")]
    [InlineData("/attachments/1/download")]
    public async Task RefusesAsync_lets_a_paired_newcomer_without_read_reach_their_checklist(string path)
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        await PairAsync(t);

        var refused = await ReadGate.RefusesAsync(new PathString(path), ReadLess("nina"), t.Db);

        Assert.False(refused);
    }

    [Theory]
    [InlineData("/GetStarted")]
    [InlineData("/GetStarted/Step")]
    [InlineData("/attachments/1/download")]
    [InlineData("/media/body.png")]
    public async Task RefusesAsync_still_refuses_a_user_no_mentor_tracks(string path)
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        await PairAsync(t);

        var refused = await ReadGate.RefusesAsync(new PathString(path), ReadLess("vic"), t.Db);

        Assert.True(refused);
    }

    [Theory]
    [InlineData("/Solutions")]
    [InlineData("/Projects/Details/1")]
    [InlineData("/Search")]
    [InlineData("/api/upload")]
    [InlineData("/api/attachments")]
    [InlineData("/Notifications")]
    public async Task RefusesAsync_opens_nothing_else_for_a_paired_newcomer(string path)
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        await PairAsync(t);

        var refused = await ReadGate.RefusesAsync(new PathString(path), ReadLess("nina"), t.Db);

        Assert.True(refused);
    }

    [Fact]
    public async Task RefusesAsync_serves_a_paired_newcomer_the_media_of_steps_that_are_theirs()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        await PairAsync(t);
        t.Db.MentorAssignments.Add(new MentorAssignment { NewcomerUsername = "ned", MentorUsername = "mia" });
        t.Db.RoadmapItems.Add(new RoadmapItem
        {
            Title = "Everyone's", SortOrder = 1, ContentHtml = "<p><img src=\"/media/body.png\"></p>"
        });
        t.Db.RoadmapItems.Add(new RoadmapItem
        {
            Title = "Nina's extra", SortOrder = 2, NewcomerUsername = "nina",
            ContentHtml = "<p><img src=\"/media/nina.png\"></p>"
        });
        t.Db.RoadmapItems.Add(new RoadmapItem
        {
            Title = "Ned's extra", SortOrder = 3, NewcomerUsername = "ned",
            ContentHtml = "<p><img src=\"/media/ned.png\"></p>"
        });
        await t.Db.SaveChangesAsync();
        var nina = ReadLess("nina");

        var template = await ReadGate.RefusesAsync(new PathString("/media/body.png"), nina, t.Db);
        var own = await ReadGate.RefusesAsync(new PathString("/media/nina.png"), nina, t.Db);
        var other = await ReadGate.RefusesAsync(new PathString("/media/ned.png"), nina, t.Db);

        Assert.False(template);
        Assert.False(own);
        Assert.True(other);
    }

    [Fact]
    public async Task RefusesAsync_refuses_a_paired_newcomer_a_content_items_media()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        await PairAsync(t);
        t.Db.Solutions.Add(new Solution { Title = "Fix", Category = "X", ContentHtml = "<p><img src=\"/media/secret.png\"></p>" });
        t.Db.RoadmapItems.Add(new RoadmapItem
        {
            Title = "Pasted", SortOrder = 1, ContentHtml = "<p><img src=\"/media/secret.png\"></p>"
        });
        await t.Db.SaveChangesAsync();

        var pasted = await ReadGate.RefusesAsync(new PathString("/media/secret.png"), ReadLess("nina"), t.Db);
        var unknown = await ReadGate.RefusesAsync(new PathString("/media/nobody.png"), ReadLess("nina"), t.Db);

        Assert.True(pasted);
        Assert.True(unknown);
    }

    private static async Task PairAsync(TestDb t)
    {
        t.Db.MentorAssignments.Add(new MentorAssignment { NewcomerUsername = "nina", MentorUsername = "mia" });
        await t.Db.SaveChangesAsync();
    }

    private static async Task SeedMediaAsync(TestDb t)
    {
        var step = new RoadmapItem
        {
            Title = "Get a laptop", SortOrder = 1,
            ContentHtml = "<p><img src=\"/media/body.png\"></p>",
            VideoUrl = "/media/clip.mp4", VideoCaptionsUrl = "/media/clip.vtt"
        };
        t.Db.RoadmapItems.Add(step);
        var solution = new Solution { Title = "Fix", Category = "X", ContentHtml = "<p><img src=\"/media/solution.png\"></p>" };
        t.Db.Solutions.Add(solution);
        await t.Db.SaveChangesAsync();
        t.Db.Attachments.Add(new Attachment { OwnerType = RoadmapService.OwnerType, OwnerId = step.Id, FileName = "file.pdf", Url = "/media/file.pdf" });
        t.Db.Attachments.Add(new Attachment { OwnerType = "Solution", OwnerId = solution.Id, FileName = "s.pdf", Url = "/media/solution.png" });
        await t.Db.SaveChangesAsync();
    }
}
