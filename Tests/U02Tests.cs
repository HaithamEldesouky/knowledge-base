using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Tests;

/// <summary>U02: a DELETE through the v1 API closes what is still queued against the item —
/// its notes, attachments and the links pointing at it — the way the UI delete does.</summary>
public class U02Tests
{
    [Fact]
    public async Task V1_delete_closes_the_items_pending_changes()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var gone = new Solution { Title = "Gone", Category = "Net", Summary = "s" };
        var other = new Solution { Title = "Other", Category = "Net", Summary = "s" };
        t.Db.Solutions.AddRange(gone, other);
        await t.Db.SaveChangesAsync();
        var mine = new TestServices(t.Db, editor).Approvals;
        await mine.SubmitAsync("Comment", "Create", "Solution", gone.Id, gone.Title, new { Body = "a note" });
        await mine.SubmitAsync("Attachment", "Create", "Solution", gone.Id, gone.Title,
            new { FileName = "notes.txt", Url = "/media/notes.txt" });
        // Filed on the other card, but pointing at the item being deleted.
        await mine.SubmitAsync("Link", "Create", "Solution", other.Id, other.Title,
            new { FromType = "Solution", FromId = other.Id, ToType = "Solution", ToId = gone.Id });

        using var adminDb = t.As(admin);
        var svc = new TestServices(adminDb, admin);
        var live = await adminDb.Solutions.SingleAsync(s => s.Id == gone.Id);
        var http = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton(svc.Approvals).BuildServiceProvider(),
        };
        http.Items["ApiWrite"] = true;

        var result = await ApiV1Endpoints.DeleteItemAsync("Solution", live, svc.Content, http);

        Assert.Equal(204, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        using var read = t.As(admin);
        var closed = await read.PendingChanges.ToListAsync();
        Assert.Equal(3, closed.Count);
        Assert.All(closed, c => Assert.Equal(PendingStatus.Rejected, c.Status));
        Assert.All(closed.Where(c => c.TargetId == gone.Id), c => Assert.Equal(ApprovalService.DeletedReason, c.Reason));
        // The link is filed on the other card, so its reason names the end that went (#328).
        Assert.Equal("the linked item “Gone” was deleted",
            closed.Single(c => c.ChangeType == ApprovalService.LinkChangeType).Reason);
    }

    [Fact]
    public async Task V1_delete_leaves_another_items_pending_changes_alone()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var doomed = new Solution { Title = "Doomed", Category = "Net", Summary = "s" };
        var kept = new Solution { Title = "Kept", Category = "Net", Summary = "s" };
        t.Db.Solutions.AddRange(doomed, kept);
        await t.Db.SaveChangesAsync();
        var mine = new TestServices(t.Db, editor).Approvals;
        await mine.SubmitAsync("Comment", "Create", "Solution", doomed.Id, doomed.Title, new { Body = "goes" });
        await mine.SubmitAsync("Comment", "Create", "Solution", kept.Id, kept.Title, new { Body = "stays" });

        using var adminDb = t.As(admin);
        var svc = new TestServices(adminDb, admin);
        var live = await adminDb.Solutions.SingleAsync(s => s.Id == doomed.Id);
        var http = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton(svc.Approvals).BuildServiceProvider(),
        };
        http.Items["ApiWrite"] = true;

        await ApiV1Endpoints.DeleteItemAsync("Solution", live, svc.Content, http);

        using var read = t.As(admin);
        var still = await read.PendingChanges.SingleAsync(c => c.Status == PendingStatus.Pending);
        Assert.Equal(kept.Id, still.TargetId);
    }

    [Fact]
    public async Task V1_delete_closes_pending_changes_in_the_api_keys_name()
    {
        var editor = FakeUser.Editor("Eve");
        var anonymous = FakeUser.Viewer("Unknown");   // what UserContext reports on an API call: no signed-in user
        using var t = new TestDb(editor);
        var gone = new Solution { Title = "Gone", Category = "Net", Summary = "s" };
        t.Db.Solutions.Add(gone);
        await t.Db.SaveChangesAsync();
        await new TestServices(t.Db, editor).Approvals
            .SubmitAsync("Comment", "Create", "Solution", gone.Id, gone.Title, new { Body = "a note" });

        using var apiDb = t.As(anonymous);
        var svc = new TestServices(apiDb, anonymous);
        var live = await apiDb.Solutions.SingleAsync(s => s.Id == gone.Id);
        var http = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton(svc.Approvals).BuildServiceProvider(),
        };
        http.Items["ApiWrite"] = true;
        http.Items["ApiActor"] = "API: Reporting key";

        await ApiV1Endpoints.DeleteItemAsync("Solution", live, svc.Content, http);

        using var read = t.As(editor);
        var closed = await read.PendingChanges.SingleAsync();
        Assert.Equal("API: Reporting key", closed.ReviewedBy);
    }
}
