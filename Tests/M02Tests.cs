using System.Text;
using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace Tests;

/// <summary>M02: a Mentor-only user (no Read) reaches the Newcomer pages through the Read gate,
/// and nothing else that needs Read.</summary>
public class M02Tests
{
    private static FakeUser MentorOnly() => new()
    {
        Name = "Mia", Username = "mia", CanRead = false, CanWrite = false, CanDelete = false, IsMentor = true
    };

    [Theory]
    [InlineData("/GetStarted")]
    [InlineData("/GetStarted/Mentees")]
    [InlineData("/GetStarted/Manage")]
    [InlineData("/GetStarted/Step")]
    [InlineData("/getstarted")]
    [InlineData("/api/upload")]
    [InlineData("/api/attachments")]
    [InlineData("/api/attachments/5/delete")]
    [InlineData("/attachments/5/download")]
    [InlineData("/n/5")]
    public void ReadGateRefuses_lets_a_mentor_without_read_reach_the_newcomer_pages(string path)
    {
        var mentor = MentorOnly();

        var refused = ReadGate.Refuses(new PathString(path), mentor);

        Assert.False(refused);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/Solutions")]
    [InlineData("/api/suggest")]
    [InlineData("/GetStartedX")]
    [InlineData("/GetStarted.css")]
    [InlineData("/media/x.png")]
    public void ReadGateRefuses_still_refuses_a_mentor_without_read_elsewhere(string path)
    {
        var mentor = MentorOnly();

        var refused = ReadGate.Refuses(new PathString(path), mentor);

        Assert.True(refused);
    }

    [Theory]
    [InlineData("/GetStarted")]
    [InlineData("/api/upload")]
    [InlineData("/api/attachments")]
    [InlineData("/attachments/5/download")]
    [InlineData("/n/5")]
    public void ReadGateRefuses_refuses_the_newcomer_pages_to_a_user_with_neither_read_nor_mentor(string path)
    {
        var user = MentorOnly();
        user.IsMentor = false;

        var refused = ReadGate.Refuses(new PathString(path), user);

        Assert.True(refused);
    }

    [Fact]
    public void ReadGateRefuses_lets_a_reader_through()
    {
        var viewer = FakeUser.Viewer("Vic");

        var refused = ReadGate.Refuses(new PathString("/Solutions"), viewer);

        Assert.False(refused);
    }

    [Fact]
    public async Task DownloadAttachmentAsync_serves_a_mentor_without_read_a_step_file_but_not_a_content_file()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        var (storage, stepAtt, solutionAtt) = await SeedAttachmentsAsync(t);

        var step = await ApiEndpoints.DownloadAttachmentAsync(stepAtt.Id, t.Db, storage, MentorOnly(), CancellationToken.None);
        var content = await ApiEndpoints.DownloadAttachmentAsync(solutionAtt.Id, t.Db, storage, MentorOnly(), CancellationToken.None);

        Assert.IsType<PhysicalFileHttpResult>(step);
        Assert.Equal(403, Assert.IsType<StatusCodeHttpResult>(content).StatusCode);
        Cleanup(storage, stepAtt, solutionAtt);
    }

    [Fact]
    public async Task DownloadAttachmentAsync_serves_a_reader_both_files()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        var (storage, stepAtt, solutionAtt) = await SeedAttachmentsAsync(t);

        var step = await ApiEndpoints.DownloadAttachmentAsync(stepAtt.Id, t.Db, storage, FakeUser.Viewer("Vic"), CancellationToken.None);
        var content = await ApiEndpoints.DownloadAttachmentAsync(solutionAtt.Id, t.Db, storage, FakeUser.Viewer("Vic"), CancellationToken.None);

        Assert.IsType<PhysicalFileHttpResult>(step);
        Assert.IsType<PhysicalFileHttpResult>(content);
        Cleanup(storage, stepAtt, solutionAtt);
    }

    private static FakeUser MentorWriterNoRead() => new()
    {
        Name = "Mo", Username = "mo", CanRead = false, CanWrite = true, CanDelete = true, IsMentor = true
    };

    /// <summary>Posts one small text file to the /api/attachments handler as <paramref name="user"/>.</summary>
    private static async Task<int?> UploadAsync(TestDb t, IUserContext user, string ownerType, int ownerId)
    {
        var bytes = Encoding.UTF8.GetBytes("notes");
        var file = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "notes.txt")
        {
            Headers = new HeaderDictionary(), ContentType = "text/plain"
        };
        var http = new DefaultHttpContext();
        http.Request.ContentType = "multipart/form-data; boundary=x";
        http.Request.Form = new FormCollection(new Dictionary<string, StringValues>
        {
            ["ownerType"] = ownerType, ["ownerId"] = ownerId.ToString()
        }, new FormFileCollection { file });

        var services = new TestServices(t.Db, user);
        var storage = new FileStorageService(new TempEnv(), NullLogger<FileStorageService>.Instance);
        var activity = new ActivityService(t.Db, user, NullLogger<ActivityService>.Instance);
        var result = await ApiEndpoints.UploadAttachmentAsync(http.Request, t.Db, storage,
            new AttachmentTextExtractor(NullLogger<AttachmentTextExtractor>.Instance), user, services.Approvals, activity, default);
        return (result as IStatusCodeHttpResult)?.StatusCode;
    }

    private static async Task<int?> DeleteAsync(TestDb t, FileStorageService storage, IUserContext user, int id)
    {
        var services = new TestServices(t.Db, user);
        var activity = new ActivityService(t.Db, user, NullLogger<ActivityService>.Instance);
        var result = await ApiEndpoints.DeleteAttachmentAsync(id, t.Db, storage, user, services.Approvals, activity, default);
        return (result as IStatusCodeHttpResult)?.StatusCode;
    }

    [Fact]
    public async Task UploadAttachmentAsync_refuses_a_mentor_writer_without_read_a_content_item_but_not_a_step()
    {
        var user = MentorWriterNoRead();
        using var t = new TestDb(user);
        var stepItem = new RoadmapItem { Title = "Get a laptop", SortOrder = 1 };
        var solution = new Solution { Title = "Fix", Category = "X" };
        t.Db.RoadmapItems.Add(stepItem);
        t.Db.Solutions.Add(solution);
        await t.Db.SaveChangesAsync();

        var content = await UploadAsync(t, user, "Solution", solution.Id);
        var step = await UploadAsync(t, user, RoadmapService.OwnerType, stepItem.Id);

        Assert.Equal(403, content);
        Assert.Equal(200, step);
        Assert.Equal(RoadmapService.OwnerType, Assert.Single(t.Db.Attachments).OwnerType);
    }

    [Fact]
    public async Task DeleteAttachmentAsync_refuses_a_mentor_deleter_without_read_a_content_file_but_not_a_step_file()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        var (storage, stepAtt, solutionAtt) = await SeedAttachmentsAsync(t);
        var user = MentorWriterNoRead();

        var content = await DeleteAsync(t, storage, user, solutionAtt.Id);
        var step = await DeleteAsync(t, storage, user, stepAtt.Id);

        Assert.Equal(403, content);
        Assert.Equal(200, step);
        Assert.Equal(solutionAtt.Id, Assert.Single(t.Db.Attachments).Id);
        Cleanup(storage, solutionAtt);
    }

    private static async Task<(FileStorageService, Attachment, Attachment)> SeedAttachmentsAsync(TestDb t)
    {
        var stepItem = new RoadmapItem { Title = "Get a laptop", SortOrder = 1 };
        var solution = new Solution { Title = "Fix", Category = "X" };
        t.Db.RoadmapItems.Add(stepItem);
        t.Db.Solutions.Add(solution);
        await t.Db.SaveChangesAsync();
        var storage = new FileStorageService(new TempEnv(), NullLogger<FileStorageService>.Instance);
        var stepAtt = new Attachment { OwnerType = RoadmapService.OwnerType, OwnerId = stepItem.Id, FileName = "s.txt",
            Url = FileStorageService.MediaPrefix + $"{Guid.NewGuid():N}.txt" };
        var solutionAtt = new Attachment { OwnerType = "Solution", OwnerId = solution.Id, FileName = "c.txt",
            Url = FileStorageService.MediaPrefix + $"{Guid.NewGuid():N}.txt" };
        await File.WriteAllTextAsync(storage.LocalPath(stepAtt.Url), "s");
        await File.WriteAllTextAsync(storage.LocalPath(solutionAtt.Url), "c");
        t.Db.Attachments.AddRange(stepAtt, solutionAtt);
        await t.Db.SaveChangesAsync();
        return (storage, stepAtt, solutionAtt);
    }

    private static void Cleanup(FileStorageService storage, params Attachment[] atts)
    {
        foreach (var a in atts) File.Delete(storage.LocalPath(a.Url));
    }
}
