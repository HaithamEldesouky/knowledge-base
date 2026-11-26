using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;

namespace Tests;

public class ServiceTests
{
    [Fact]
    public void Sanitizer_strips_script_but_keeps_content()
    {
        var san = new HtmlSanitizerService();
        var clean = san.Sanitize("<p>ok<script>steal()</script></p>") ?? "";
        Assert.DoesNotContain("<script", clean, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ok", clean);
    }

    [Fact]
    public void Revision_serialize_then_apply_restores_fields()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        var rev = new RevisionService(t.Db);
        var snapshotOf = new Solution { Title = "Orig", Category = "Net", Summary = "S", ContentHtml = "<p>H</p>", Tags = "a,b", IsPublished = true };
        var json = rev.Serialize("Solution", snapshotOf);

        var target = new Solution { Title = "Changed", Category = "Other" };
        rev.Apply("Solution", target, json);

        Assert.Equal("Orig", target.Title);
        Assert.Equal("Net", target.Category);
        Assert.Equal("<p>H</p>", target.ContentHtml);
        Assert.True(target.IsPublished);
    }

    [Fact]
    public async Task ResolveTitles_returns_titles_by_type()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        var sol = new Solution { Title = "My Solution", Category = "Net" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();

        var titles = await t.Db.ResolveTitlesAsync("Solution", new[] { sol.Id });
        Assert.Equal("My Solution", titles[sol.Id]);
    }

    [Fact]
    public async Task FindItem_returns_item_of_the_named_type_or_null()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        var sol = new Solution { Title = "My Solution", Category = "Net" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();

        var found = await t.Db.FindItemAsync("Solution", sol.Id);
        var wrongType = await t.Db.FindItemAsync("TaskReport", sol.Id);
        var unknownType = await t.Db.FindItemAsync("Faq", sol.Id);

        Assert.Same(sol, found);
        Assert.Null(wrongType);
        Assert.Null(unknownType);
    }

    [Fact]
    public void ActivityLinkFor_links_content_types_and_nothing_else()
    {
        var report = new ActivityLog { EntityType = "TaskReport", EntityId = 7 };
        var contact = new ActivityLog { EntityType = "Contact", EntityId = 7 };

        var reportLink = ITKnowledgeBase.Pages.Activity.IndexModel.LinkFor(report);
        var contactLink = ITKnowledgeBase.Pages.Activity.IndexModel.LinkFor(contact);

        Assert.Equal("/TaskReports/Details/7", reportLink);
        Assert.Equal("#", contactLink);
    }

    [Fact]
    public async Task Links_are_directionless_and_show_on_both_ends()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        var sol = new Solution { Title = "Sol", Category = "Net" };
        var scr = new Script { Title = "Scr", Language = "powershell", Code = "x" };
        t.Db.Solutions.Add(sol); t.Db.Scripts.Add(scr);
        await t.Db.SaveChangesAsync();

        var links = new LinkService(t.Db);
        Assert.True(await links.AddAsync("Solution", sol.Id, "Script", scr.Id, "tester"));
        // Adding the reverse is a no-op (normalized to one row).
        Assert.False(await links.AddAsync("Script", scr.Id, "Solution", sol.Id, "tester"));

        var fromSol = await links.GetRelatedAsync("Solution", sol.Id);
        var fromScr = await links.GetRelatedAsync("Script", scr.Id);
        Assert.Contains(fromSol, r => r.Type == "Script" && r.Id == scr.Id);
        Assert.Contains(fromScr, r => r.Type == "Solution" && r.Id == sol.Id);
    }

    [Fact]
    public async Task User_lists_add_and_remove_items()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        var sol = new Solution { Title = "Sol", Category = "Net" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();

        var svc = new ListService(t.Db);
        var list = await svc.CreateAsync("alice", "New-hire setup");
        Assert.True(await svc.AddAsync(list.Id, "alice", "Solution", sol.Id));

        var lists = await svc.GetListsAsync("alice");
        Assert.Single(lists);
        var items = await svc.ResolveItemsAsync(lists[0]);
        Assert.Single(items);
        Assert.Equal(sol.Id, items[0].Id);

        await svc.RemoveAsync(list.Id, "alice", "Solution", sol.Id);
        var after = await svc.GetListsAsync("alice");
        Assert.Empty(after[0].Items);
    }

    [Fact]
    public async Task List_add_is_scoped_to_the_owner()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        var sol = new Solution { Title = "Sol", Category = "Net" };
        t.Db.Solutions.Add(sol);
        await t.Db.SaveChangesAsync();

        var svc = new ListService(t.Db);
        var aliceList = await svc.CreateAsync("alice", "Alice list");
        // Bob can't add to Alice's list.
        Assert.False(await svc.AddAsync(aliceList.Id, "bob", "Solution", sol.Id));
    }
}
