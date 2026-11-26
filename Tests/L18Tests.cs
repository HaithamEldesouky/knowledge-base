using System.Text;
using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace Tests;

/// <summary>L18: a mentor adds or removes files only on template steps and on steps tailored for
/// their own newcomers — not on another mentor's newcomer's step.</summary>
public class L18Tests
{
    private static FakeUser Mentor(string username) => new()
    {
        Name = username, Username = username, CanRead = true, CanWrite = false, CanDelete = false, IsMentor = true
    };

    private static async Task<(RoadmapItem Template, RoadmapItem Neds, RoadmapItem Others)> SeedStepsAsync(TestDb t)
    {
        t.Db.MentorAssignments.Add(new MentorAssignment { NewcomerUsername = "ned", MentorUsername = "mia", AssignedAt = DateTime.UtcNow });
        t.Db.MentorAssignments.Add(new MentorAssignment { NewcomerUsername = "olga", MentorUsername = "max", AssignedAt = DateTime.UtcNow });
        var template = new RoadmapItem { Title = "Get a laptop", SortOrder = 1 };
        var neds = new RoadmapItem { Title = "Ned's own step", SortOrder = 2, NewcomerUsername = "ned" };
        var others = new RoadmapItem { Title = "Olga's own step", SortOrder = 3, NewcomerUsername = "olga" };
        t.Db.RoadmapItems.AddRange(template, neds, others);
        await t.Db.SaveChangesAsync();
        return (template, neds, others);
    }

    private static FileStorageService Storage() => new(new TempEnv(), NullLogger<FileStorageService>.Instance);

    private static async Task<int?> UploadAsync(TestDb t, IUserContext user, int stepId)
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
            ["ownerType"] = RoadmapService.OwnerType, ["ownerId"] = stepId.ToString()
        }, new FormFileCollection { file });

        var services = new TestServices(t.Db, user);
        var activity = new ActivityService(t.Db, user, NullLogger<ActivityService>.Instance);
        var result = await ApiEndpoints.UploadAttachmentAsync(http.Request, t.Db, Storage(),
            new AttachmentTextExtractor(NullLogger<AttachmentTextExtractor>.Instance), user, services.Approvals, activity, default);
        return (result as IStatusCodeHttpResult)?.StatusCode;
    }

    private static async Task<int?> DeleteAsync(TestDb t, IUserContext user, int stepId)
    {
        var att = new Attachment { OwnerType = RoadmapService.OwnerType, OwnerId = stepId, FileName = "s.txt",
            Url = FileStorageService.MediaPrefix + $"{Guid.NewGuid():N}.txt" };
        t.Db.Attachments.Add(att);
        await t.Db.SaveChangesAsync();

        var services = new TestServices(t.Db, user);
        var activity = new ActivityService(t.Db, user, NullLogger<ActivityService>.Instance);
        var result = await ApiEndpoints.DeleteAttachmentAsync(att.Id, t.Db, Storage(), user, services.Approvals, activity, default);
        return (result as IStatusCodeHttpResult)?.StatusCode;
    }

    [Fact]
    public async Task UploadAttachmentAsync_refuses_a_mentor_on_another_mentors_newcomers_step()
    {
        var mia = Mentor("mia");
        using var t = new TestDb(mia);
        var (_, _, others) = await SeedStepsAsync(t);

        var status = await UploadAsync(t, mia, others.Id);

        Assert.Equal(403, status);
        Assert.Empty(t.Db.Attachments);
    }

    [Fact]
    public async Task UploadAttachmentAsync_lets_a_mentor_manage_their_own_newcomers_step_and_the_template()
    {
        var mia = Mentor("mia");
        using var t = new TestDb(mia);
        var (template, neds, _) = await SeedStepsAsync(t);

        var own = await UploadAsync(t, mia, neds.Id);
        var shared = await UploadAsync(t, mia, template.Id);

        Assert.Equal(200, own);
        Assert.Equal(200, shared);
        Assert.Equal(2, t.Db.Attachments.Count());
    }

    [Fact]
    public async Task UploadAttachmentAsync_lets_an_admin_manage_any_newcomers_step()
    {
        var admin = FakeUser.Admin("Ada");
        using var t = new TestDb(admin);
        var (_, _, others) = await SeedStepsAsync(t);

        var status = await UploadAsync(t, admin, others.Id);

        Assert.Equal(200, status);
    }

    [Fact]
    public async Task DeleteAttachmentAsync_refuses_a_mentor_on_another_mentors_newcomers_step()
    {
        var mia = Mentor("mia");
        using var t = new TestDb(mia);
        var (_, _, others) = await SeedStepsAsync(t);

        var status = await DeleteAsync(t, mia, others.Id);

        Assert.Equal(403, status);
        Assert.Single(t.Db.Attachments);
    }

    [Fact]
    public async Task DeleteAttachmentAsync_lets_a_mentor_manage_their_own_newcomers_step_and_the_template()
    {
        var mia = Mentor("mia");
        using var t = new TestDb(mia);
        var (template, neds, _) = await SeedStepsAsync(t);

        var own = await DeleteAsync(t, mia, neds.Id);
        var shared = await DeleteAsync(t, mia, template.Id);

        Assert.Equal(200, own);
        Assert.Equal(200, shared);
        Assert.Empty(t.Db.Attachments);
    }
}
