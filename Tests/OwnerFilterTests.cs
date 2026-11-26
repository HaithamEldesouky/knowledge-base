using ITKnowledgeBase.Models;

namespace Tests;

/// <summary>The "All owners" filter on the Projects and the Tasks and Reports lists (OwnerRef.OptionsAsync /
/// WhereOwner): it offers each owner that has an item, by display name, then N/A, and narrows the list to one.</summary>
public class OwnerFilterTests
{
    private static TestDb Seed(FakeUser user)
    {
        var t = new TestDb(user);
        t.Db.Users.Add(new AppUser { Username = "alice", DisplayName = "Alice", PasswordHash = "x", Role = "Editor", CanRead = true, CanWrite = true });
        t.Db.Users.Add(new AppUser { Username = "bob", DisplayName = "Bob", PasswordHash = "x", Role = "Editor", CanRead = true, CanWrite = true });
        t.Db.Projects.AddRange(
            new Project { Name = "Portal", OwnerUsername = "bob" },
            new Project { Name = "SCVMM", OwnerUsername = "alice" },
            new Project { Name = "MDT", OwnerUsername = "N/A" },
            new Project { Name = "Backup", OwnerUsername = "alice" });
        t.Db.TaskReports.AddRange(
            new TaskReport { Title = "Weekly checks", Category = "C", Summary = "s", ContentHtml = "<p>x</p>", OwnerUsername = "alice" },
            new TaskReport { Title = "Licence audit", Category = "C", Summary = "s", ContentHtml = "<p>x</p>", OwnerUsername = "N/A" });
        t.Db.SaveChanges();
        return t;
    }

    private static async Task<ITKnowledgeBase.Pages.Projects.IndexModel> ProjectsAsync(string? owner)
    {
        var user = FakeUser.Admin("admin");
        var t = Seed(user);
        var page = new ITKnowledgeBase.Pages.Projects.IndexModel(t.Db, new TestServices(t.Db, user).Approvals);
        await page.OnGetAsync(null, null, null, owner);
        return page;
    }

    [Fact]
    public async Task Projects_offer_each_owner_by_name_then_NA()
    {
        var page = await ProjectsAsync(null);

        Assert.Equal(new[] { ("alice", "Alice"), ("bob", "Bob"), ("N/A", "N/A") }, page.Owners);
        Assert.Equal(4, page.Projects.Count);
    }

    [Fact]
    public async Task Projects_narrow_to_one_owner_ignoring_case()
    {
        var page = await ProjectsAsync("ALICE");

        Assert.Equal(new[] { "Backup", "SCVMM" }, page.Projects.Select(p => p.Name));
    }

    [Fact]
    public async Task Projects_NA_lists_the_unowned_ones()
    {
        var page = await ProjectsAsync("N/A");

        Assert.Equal(new[] { "MDT" }, page.Projects.Select(p => p.Name));
    }

    [Fact]
    public async Task Task_reports_use_the_same_filter()
    {
        var user = FakeUser.Admin("admin");
        using var t = Seed(user);
        var page = new ITKnowledgeBase.Pages.TaskReports.IndexModel(t.Db, new TestServices(t.Db, user).Approvals);

        await page.OnGetAsync(null, null, null, null, "alice");

        Assert.Equal(new[] { ("alice", "Alice"), ("N/A", "N/A") }, page.Owners);
        Assert.Equal(new[] { "Weekly checks" }, page.TaskReports.Select(r => r.Title));
    }
}
