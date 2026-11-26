using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;

namespace Tests;

/// <summary>
/// The Queue (<see cref="Request"/>) is a content type like any other, so what is worth
/// asserting is that it was wired into every switch a content type has to appear in —
/// those are the places a new type is silently missing from rather than failing loudly.
/// </summary>
public class QueueRequestTests
{
    private static TestDb Seed()
    {
        var t = new TestDb(FakeUser.Admin("seed"));
        t.Db.Requests.AddRange(
            new Request
            {
                Title = "AI assistant subscription", Category = "Subscriptions",
                Handling = "Approval: Alex Morgan → Sam Patel → Jordan Lee",
                TemplateName = "AI-Service-Subscription",
                Summary = "An AI assistant seat for a user.", IsPublished = true, UpdatedBy = "Alice"
            },
            new Request
            {
                Title = "Draft transfer", Category = "Transfers",
                Handling = "Transfer to: Infrastructure team",
                IsPublished = false, UpdatedBy = "Alice"
            });
        t.Db.SaveChanges();
        return t;
    }

    [Fact]
    public void Request_is_a_linkable_content_type()
    {
        Assert.Contains("Request", ContentTypes.All);
        Assert.Equal(typeof(Request), ContentTypes.ClrType("Request"));
    }

    [Fact]
    public void Details_url_is_the_pluralised_type()
    {
        // The UI label is Queue; the route is /Requests, because DetailsUrl pluralises the type.
        Assert.Equal("/Requests/Details/7", ContentTypes.DetailsUrl("Request", 7));
    }

    [Fact]
    public async Task Titles_resolve_for_cross_links_and_lists()
    {
        using var t = Seed();
        var titles = await t.Db.ResolveTitlesAsync("Request", new[] { 1 });
        Assert.Equal("AI assistant subscription", titles[1]);
    }

    [Fact]
    public async Task One_item_loads_by_type_and_id()
    {
        using var t = Seed();
        var item = await t.Db.FindItemAsync("Request", 1);
        Assert.NotNull(item);
        Assert.Equal("AI assistant subscription", item!.Title);
    }

    [Fact]
    public void Card_fields_read_and_write_the_right_properties()
    {
        var r = new Request { Title = "T", Summary = "S", Category = "C" };
        Assert.Equal(("T", "S"), ContentTypes.CardFields(r));

        ContentTypes.SetCardFields(r, "T2", "S2");
        Assert.Equal("T2", r.Title);
        Assert.Equal("S2", r.Summary);
    }

    [Fact]
    public void The_draft_filter_applies_like_every_other_content_type()
    {
        using var t = Seed();
        using var bob = t.As(new FakeUser { Name = "Bob", Username = "bob", CanWrite = true });
        var titles = bob.Requests.Select(r => r.Title).ToList();
        Assert.Contains("AI assistant subscription", titles);
        Assert.DoesNotContain("Draft transfer", titles);   // Alice's draft
    }

    [Fact]
    public void Handling_and_the_template_are_versioned()
    {
        // They are the two fields this type adds, and the ones somebody will want the
        // history of after a request goes to the wrong approver.
        using var t = Seed();
        var revisions = new RevisionService(t.Db);
        var json = revisions.Serialize("Request", t.Db.Requests.First());

        Assert.Contains("Handling", json);
        Assert.Contains("TemplateName", json);
        Assert.Contains("Sam Patel", json);
    }

    [Fact]
    public void A_version_is_titled_by_the_request_type()
    {
        Assert.Equal("AI assistant subscription",
            RevisionService.TitleOf(new Request { Title = "AI assistant subscription" }));
    }
}
