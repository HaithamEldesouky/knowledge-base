using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>U06: the author's approval bell names what was approved — "approved your solution edit",
/// not the generic "approved your change" — the way the rejection bell already does.</summary>
public class U06Tests
{
    [Fact]
    public async Task ApproveAsync_bell_names_the_kind_of_change()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = new Solution { Title = "Live", Category = "Net", Summary = "as published" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        await new TestServices(t.Db, editor).Content.UpdateAsync("Solution", sol, s => s.Title = "Rewritten", null);
        var changeId = (await t.Db.PendingChanges.SingleAsync()).Id;
        using var adminDb = t.As(admin);

        var (ok, error) = await new TestServices(adminDb, admin).Approvals.ApproveAsync(changeId);

        Assert.True(ok, error);
        var note = await t.As(admin).Notifications.SingleAsync(n => n.Username == "eve");
        Assert.Contains("approved your solution edit", note.Text);
        Assert.DoesNotContain("approved your change", note.Text);
    }

    [Fact]
    public async Task ApproveAsync_bell_names_a_note_the_same_way_the_rejection_bell_does()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = new Solution { Title = "Live", Category = "Net", Summary = "as published" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        var change = await new TestServices(t.Db, editor).Approvals
            .SubmitAsync("Comment", "Create", "Solution", sol.Id, sol.Title, new { Body = "a note" });
        using var adminDb = t.As(admin);

        var (ok, error) = await new TestServices(adminDb, admin).Approvals.ApproveAsync(change.Id);

        Assert.True(ok, error);
        var note = await t.As(admin).Notifications.SingleAsync(n => n.Username == "eve");
        Assert.Contains($"approved your {ApprovalService.Describe(change)}", note.Text);
    }
}
