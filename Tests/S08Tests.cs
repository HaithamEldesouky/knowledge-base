using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>S08: the rejection bell names the kind of change (note/link/attachment/content item),
/// matching the wording the rejection mail already carries, instead of always saying just "change".</summary>
public class S08Tests
{
    private static async Task<Solution> SeedSolutionAsync(TestDb t, string title = "Live")
    {
        var sol = new Solution { Title = title, Category = "Net", Summary = "s" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        return sol;
    }

    private static async Task<string> RejectedBellTextAsync(TestDb t, FakeUser admin, int changeId)
    {
        var (ok, error) = await new TestServices(t.As(admin), admin).Approvals.RejectAsync(changeId, "Not needed");
        Assert.True(ok, error);
        var note = await t.As(admin).Notifications.SingleAsync();
        return note.Text;
    }

    [Fact]
    public async Task Rejecting_a_note_names_it_in_the_bell()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t);
        var change = await new TestServices(t.Db, editor).Approvals
            .SubmitAsync("Comment", "Create", "Solution", sol.Id, sol.Title, new { Body = "a note" });

        var text = await RejectedBellTextAsync(t, admin, change.Id);

        Assert.Contains("new note", text);
    }

    [Fact]
    public async Task Rejecting_a_link_names_it_in_the_bell()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var from = await SeedSolutionAsync(t, "From");
        var to = await SeedSolutionAsync(t, "To");
        var change = await new TestServices(t.Db, editor).Approvals.SubmitAsync("Link", "Create", "Solution", from.Id, from.Title,
            new { FromType = "Solution", FromId = from.Id, ToType = "Solution", ToId = to.Id });

        var text = await RejectedBellTextAsync(t, admin, change.Id);

        Assert.Contains("new link", text);
    }

    [Fact]
    public async Task Rejecting_an_attachment_names_it_in_the_bell()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t);
        var change = await new TestServices(t.Db, editor).Approvals.SubmitAsync("Attachment", "Create", "Solution", sol.Id, "notes.txt",
            new { FileName = "notes.txt" });

        var text = await RejectedBellTextAsync(t, admin, change.Id);

        Assert.Contains("new attachment", text);
    }

    [Fact]
    public async Task Rejecting_a_content_item_edit_names_it_in_the_bell()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t);
        var outcome = await new TestServices(t.Db, editor).Content
            .UpdateAsync("Solution", sol, s => s.Title = "Rewritten", null);
        Assert.Equal(SaveOutcome.PendingApproval, outcome);
        var change = await t.Db.PendingChanges.SingleAsync();

        var text = await RejectedBellTextAsync(t, admin, change.Id);

        Assert.Contains("solution edit", text);
    }
}
