using ITKnowledgeBase.Models;

namespace Tests;

/// <summary>The Solutions list's "Most common" sort (the default): most tickets resolved first,
/// uncounted solutions after them, newest first.</summary>
public class SolutionSortTests
{
    private static Solution Item(string title, int? tickets, DateTime updated) => new()
    {
        Title = title, Category = "General", Summary = "s", ContentHtml = "<p>x</p>",
        TicketCount = tickets, UpdatedAt = updated, CreatedAt = updated,
    };

    private static async Task<List<string>> ListAsync(string? sort)
    {
        var user = FakeUser.Admin("admin");
        using var t = new TestDb(user);
        var day = new DateTime(2026, 11, 1);
        t.Db.Solutions.AddRange(
            Item("Uncounted old", null, day),
            Item("Few tickets", 5, day),
            Item("Uncounted new", null, day.AddDays(3)),
            Item("Most tickets", 1012, day.AddDays(-30)),
            Item("Some tickets", 149, day.AddDays(1)));
        await t.Db.SaveChangesAsync();
        var page = new ITKnowledgeBase.Pages.Solutions.IndexModel(t.Db, new TestServices(t.Db, user).Approvals);

        await page.OnGetAsync(null, null, null, sort);

        return page.Solutions.Select(s => s.Title).ToList();
    }

    [Fact]
    public async Task Default_sort_puts_most_tickets_first_then_uncounted_newest_first()
    {
        var titles = await ListAsync(null);

        Assert.Equal(new[] { "Most tickets", "Some tickets", "Few tickets", "Uncounted new", "Uncounted old" }, titles);
    }

    [Fact]
    public async Task Updated_sort_ignores_ticket_counts()
    {
        var titles = await ListAsync("updated");

        Assert.Equal(new[] { "Uncounted new", "Some tickets" }, titles.Take(2));
        Assert.Equal("Most tickets", titles[^1]);
    }
}
