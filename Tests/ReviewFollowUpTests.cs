using System.Text.Json;
using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages.Approvals;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;

namespace Tests;

/// <summary>#215: follow-ups from the #132 and #156 reviews — a note on a missing item is refused,
/// approving a link that already exists logs nothing, and the queue marks a submitted draft.</summary>
public class ReviewFollowUpTests
{
    [Fact]
    public async Task AddCommentAsync_refuses_a_note_on_a_missing_item()
    {
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(admin);

        var status = await AddCommentAsync(t, admin, "Solution", 999);

        Assert.Equal(404, status);
        Assert.False(await t.Db.Comments.AnyAsync());
        Assert.False(await t.Db.PendingChanges.AnyAsync());
    }

    [Fact]
    public async Task AddCommentAsync_stores_a_note_on_an_existing_item()
    {
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(admin);
        var sol = await SeedAsync(t, "Fix");

        var status = await AddCommentAsync(t, admin, "Solution", sol.Id);

        Assert.Equal(200, status);
        Assert.Equal(sol.Id, (await t.Db.Comments.SingleAsync()).ItemId);
    }

    [Fact]
    public async Task ApproveAsync_logs_no_created_link_when_the_link_already_exists()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var from = await SeedAsync(t, "From");
        var to = await SeedAsync(t, "To");
        var change = await new TestServices(t.Db, editor).Approvals.SubmitAsync("Link", "Create", "Solution", from.Id, from.Title,
            new { FromType = "Solution", FromId = from.Id, ToType = "Solution", ToId = to.Id });
        using var adminDb = t.As(admin);
        await new LinkService(adminDb).AddAsync("Solution", to.Id, "Solution", from.Id, "Root");

        var (ok, _) = await new TestServices(adminDb, admin).Approvals.ApproveAsync(change.Id);

        Assert.True(ok);
        Assert.Single(await adminDb.Links.ToListAsync());
        Assert.False(await adminDb.ActivityLogs.AnyAsync(a => a.Action == "Created" && a.EntityType == "Link"));
    }

    [Fact]
    public void IsDraft_marks_an_unpublished_submission_only()
    {
        var draft = Change("Create", new { Title = "T", IsPublished = false });
        var published = Change("Update", new { Title = "T", IsPublished = true });
        var deletion = Change("Delete", new { IsPublished = false });

        Assert.True(IndexModel.IsDraft(draft));
        Assert.False(IndexModel.IsDraft(published));
        Assert.False(IndexModel.IsDraft(deletion));
    }

    private static PendingChange Change(string action, object payload) => new()
    {
        ChangeType = "Solution", Action = action, TargetType = "Solution", Title = "T",
        PayloadJson = JsonSerializer.Serialize(payload)
    };

    private static async Task<int?> AddCommentAsync(TestDb t, IUserContext user, string itemType, int itemId)
    {
        var http = new DefaultHttpContext();
        http.Request.ContentType = "application/x-www-form-urlencoded";
        http.Request.Form = new FormCollection(new Dictionary<string, StringValues>
        {
            ["itemType"] = itemType, ["itemId"] = itemId.ToString(), ["body"] = "a note"
        });
        var services = new TestServices(t.Db, user);
        var activity = new ActivityService(t.Db, user, NullLogger<ActivityService>.Instance);
        var result = await ApiEndpoints.AddCommentAsync(http.Request, t.Db, user,
            new NotificationService(t.Db), services.Approvals, activity, default);
        return (result as IStatusCodeHttpResult)?.StatusCode;
    }

    private static async Task<Solution> SeedAsync(TestDb t, string title)
    {
        var sol = new Solution { Title = title, Category = "Net", Summary = "s" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        return sol;
    }
}
