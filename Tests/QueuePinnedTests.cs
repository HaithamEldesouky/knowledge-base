using ITKnowledgeBase.Models;

namespace Tests;

/// <summary>Pinned Queue entries open the list whatever the sort; the sort orders the rest.</summary>
public class QueuePinnedTests
{
    private static async Task<List<string>> ListAsync(string? sort)
    {
        var user = FakeUser.Admin("admin");
        using var t = new TestDb(user);
        var day = new DateTime(2026, 11, 1);
        t.Db.Requests.AddRange(
            new Request { Title = "Adobe licence", Category = "Subscriptions", UpdatedAt = day.AddDays(5), ViewCount = 50 },
            new Request { Title = "Zoom licence", Category = "Subscriptions", UpdatedAt = day.AddDays(1), ViewCount = 1, IsPinned = true },
            new Request { Title = "Slack subscription", Category = "Subscriptions", UpdatedAt = day, ViewCount = 9 });
        await t.Db.SaveChangesAsync();
        var page = new ITKnowledgeBase.Pages.Requests.IndexModel(t.Db, new TestServices(t.Db, user).Approvals);

        await page.OnGetAsync(null, null, null, sort);

        return page.Requests.Select(r => r.Title).ToList();
    }

    [Fact]
    public async Task Default_sort_puts_pinned_first_then_a_to_z()
    {
        var titles = await ListAsync(null);

        Assert.Equal(new[] { "Zoom licence", "Adobe licence", "Slack subscription" }, titles);
    }

    [Fact]
    public async Task Most_viewed_sort_still_puts_pinned_first()
    {
        var titles = await ListAsync("views");

        Assert.Equal(new[] { "Zoom licence", "Adobe licence", "Slack subscription" }, titles);
    }
}
