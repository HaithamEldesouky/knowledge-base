using ITKnowledgeBase.Models;

namespace Tests;

/// <summary>The Scripts list's "Most common" sort (the default): ranked by the ticket count of the
/// solution each script is linked to; scripts with no linked or no counted solution after them, newest first.</summary>
public class ScriptSortTests
{
    private static Solution Sol(string title, int? tickets) => new()
    {
        Title = title, Category = "General", Summary = "s", ContentHtml = "<p>x</p>", TicketCount = tickets,
    };

    private static Script Item(string title, Solution? solution, DateTime updated) => new()
    {
        Title = title, Description = "d", Code = "x", Solution = solution, UpdatedAt = updated, CreatedAt = updated,
    };

    private static async Task<List<string>> ListAsync(string? sort)
    {
        var user = FakeUser.Admin("admin");
        using var t = new TestDb(user);
        var day = new DateTime(2026, 11, 1);
        var many = Sol("Password", 1012);
        var some = Sol("Slow laptop", 149);
        var none = Sol("No network", null);
        t.Db.Scripts.AddRange(
            Item("No solution old", null, day),
            Item("Uncounted solution new", none, day.AddDays(3)),
            Item("Most tickets", many, day.AddDays(-30)),
            Item("Some tickets older", some, day),
            Item("Some tickets newer", some, day.AddDays(1)));
        await t.Db.SaveChangesAsync();
        var page = new ITKnowledgeBase.Pages.Scripts.IndexModel(t.Db, new TestServices(t.Db, user).Approvals);

        await page.OnGetAsync(null, null, null, sort);

        return page.Scripts.Select(s => s.Title).ToList();
    }

    [Fact]
    public async Task Default_sort_ranks_by_the_linked_solutions_ticket_count()
    {
        var titles = await ListAsync(null);

        Assert.Equal(new[] { "Most tickets", "Some tickets newer", "Some tickets older", "Uncounted solution new", "No solution old" }, titles);
    }

    [Fact]
    public async Task Updated_sort_ignores_ticket_counts()
    {
        var titles = await ListAsync("updated");

        Assert.Equal("Uncounted solution new", titles[0]);
        Assert.Equal("Most tickets", titles[^1]);
    }
}
