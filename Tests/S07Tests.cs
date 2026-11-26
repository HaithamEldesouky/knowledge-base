using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages.Approvals;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>S07: the Approvals queue reads a pending link change as "Link: &lt;type&gt; “&lt;title&gt;”
/// ↔ &lt;type&gt; “&lt;title&gt;”" instead of the raw ids its payload carries, and falls back to the
/// type and id when an end has been deleted.</summary>
public class S07Tests
{
    [Fact]
    public async Task Link_change_reads_as_both_item_titles()
    {
        var editor = FakeUser.Editor("Eve");
        using var t = new TestDb(editor);
        var from = await SeedSolutionAsync(t, "Backups");
        var to = await SeedScriptAsync(t, "Nightly run");
        var change = await LinkChangeAsync(t, editor, from, "Script", to.Id);

        var summaries = await IndexModel.ResolveLinkSummariesAsync(t.Db, new[] { change });

        Assert.Equal("Link: Solution “Backups” ↔ Script “Nightly run”", summaries[change.Id]);
    }

    [Fact]
    public async Task Link_change_names_a_deleted_end_by_type_and_id()
    {
        var editor = FakeUser.Editor("Eve");
        var admin = FakeUser.Admin("Root");
        using var t = new TestDb(editor);
        var from = await SeedSolutionAsync(t, "Backups");
        var to = await SeedScriptAsync(t, "Gone");
        var change = await LinkChangeAsync(t, editor, from, "Script", to.Id);
        using (var adminDb = t.As(admin))
        {
            adminDb.Scripts.Remove(await adminDb.Scripts.SingleAsync(s => s.Id == to.Id));
            await adminDb.SaveChangesAsync();
        }

        using var readDb = t.As(admin);
        var summaries = await IndexModel.ResolveLinkSummariesAsync(readDb, new[] { change });

        Assert.Equal($"Link: Solution “Backups” ↔ Script #{to.Id}", summaries[change.Id]);
    }

    [Fact]
    public async Task Link_change_names_an_unpublished_end()
    {
        var editor = FakeUser.Editor("Eve");
        var other = FakeUser.Editor("Otto");
        using var t = new TestDb(editor);
        var from = await SeedSolutionAsync(t, "Backups");
        var draft = await SeedSolutionAsync(t, "Draft note", published: false);
        var change = await LinkChangeAsync(t, editor, from, "Solution", draft.Id);

        using var otherDb = t.As(other);
        var summaries = await IndexModel.ResolveLinkSummariesAsync(otherDb, new[] { change });

        Assert.Equal("Link: Solution “Backups” ↔ Solution “Draft note”", summaries[change.Id]);
    }

    [Fact]
    public async Task A_non_link_change_has_no_summary()
    {
        var editor = FakeUser.Editor("Eve");
        using var t = new TestDb(editor);
        var sol = await SeedSolutionAsync(t, "Backups");
        var change = await new TestServices(t.Db, editor).Approvals
            .SubmitAsync("Comment", "Create", "Solution", sol.Id, sol.Title, new { Body = "a note" });

        var summaries = await IndexModel.ResolveLinkSummariesAsync(t.Db, new[] { change });

        Assert.Empty(summaries);
    }

    private static Task<PendingChange> LinkChangeAsync(TestDb t, FakeUser editor, Solution from, string toType, int toId)
        => new TestServices(t.Db, editor).Approvals.SubmitAsync("Link", "Create", "Solution", from.Id, from.Title,
            new { FromType = "Solution", FromId = from.Id, ToType = toType, ToId = toId });

    private static async Task<Solution> SeedSolutionAsync(TestDb t, string title, bool published = true)
    {
        var sol = new Solution { Title = title, Category = "Net", Summary = "s", IsPublished = published };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();
        return sol;
    }

    private static async Task<Script> SeedScriptAsync(TestDb t, string title)
    {
        var script = new Script { Title = title, Language = "PowerShell", Description = "d", Code = "echo hi" };
        t.Db.Scripts.Add(script);
        await t.Db.SaveChangesAsync();
        return script;
    }
}
