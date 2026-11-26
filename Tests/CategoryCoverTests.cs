using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>
/// A content item saved without a picture gets its category cover at once (not only at the next
/// restart), and a Queue entry's cover is its team's banner.
/// </summary>
public class CategoryCoverTests
{
    [Fact]
    public void Slugs_match_the_banners_shipped_in_wwwroot()
    {
        var dir = Path.GetDirectoryName(RepoFile.Locate("wwwroot", "img", "seed", "cover-general.svg"))!;
        var shipped = Directory.GetFiles(dir, "cover-*.svg")
            .Select(f => Path.GetFileNameWithoutExtension(f)["cover-".Length..]).Order().ToList();

        Assert.Equal(shipped, CategoryCovers.Slugs.Order().ToList());
    }

    [Theory]
    [InlineData("Service Desk", "service-desk")]
    [InlineData("Infra", "infra")]
    [InlineData("Internal Applications", "internal-applications")]
    [InlineData("Allocation", "allocation")]
    public void A_queue_entry_takes_its_category_banner_before_any_keyword(string category, string slug)
    {
        // "Adobe Photoshop licence" would match the subscriptions keyword; the team wins.
        var r = new Request { Title = "Adobe Photoshop licence", Category = category };

        Assert.Equal(CategoryCovers.Url(slug), CategoryCovers.For(r));
    }

    [Fact]
    public void Other_types_still_look_at_their_words_first()
    {
        Assert.Equal(CategoryCovers.Url("hardware"), CategoryCovers.For(new TaskReport { Title = "Datacenter Utilization", Category = "Repetitive Task" }));
        Assert.Equal(CategoryCovers.Url("printing"), CategoryCovers.For(new TaskReport { Title = "Printer Sheet Handling", Category = "Repetitive Task" }));
        Assert.Equal(CategoryCovers.Url("report"), CategoryCovers.For(new TaskReport { Title = "Quarterly figures", Category = "Repetitive Report" }));
        Assert.Equal(CategoryCovers.Url("vpn"), CategoryCovers.For(new Solution { Title = "VPN drops", Category = "Network" }));
    }

    [Fact]
    public void Slug_turns_a_category_into_a_file_name()
    {
        Assert.Equal("internal-applications", CategoryCovers.Slug(" Internal  Applications "));
        Assert.Equal("", CategoryCovers.Slug(null));
    }

    [Fact]
    public async Task Saving_an_item_without_a_picture_gives_it_a_cover_and_keeps_a_chosen_one()
    {
        using var t = new TestDb(FakeUser.Admin("Boss"));
        var blank = new Request { Title = "Zoom", Category = "Service Desk" };
        var chosen = new Request { Title = "Claude", Category = "Service Desk", ThumbnailUrl = "/media/mine.png" };
        t.Db.Requests.AddRange(blank, chosen);

        CategoryCoverInterceptor.Apply(t.Db);
        await t.Db.SaveChangesAsync();

        Assert.Equal(CategoryCovers.Url("service-desk"), blank.ThumbnailUrl);
        Assert.Equal("/media/mine.png", chosen.ThumbnailUrl);
    }

    [Fact]
    public void The_app_registers_the_interceptor_on_its_DbContext()
    {
        var source = RepoFile.Read("Services", "ServiceRegistration.cs");

        Assert.Contains("AddSingleton<CategoryCoverInterceptor>()", source);
        Assert.Contains("GetRequiredService<CategoryCoverInterceptor>()", source);
    }

    [Fact]
    public async Task The_startup_backfill_covers_queue_entries_too()
    {
        using var t = new TestDb(FakeUser.Admin("Boss"));
        t.Db.Requests.Add(new Request { Title = "Outlook photo", Category = "Infra" });
        await t.Db.SaveChangesAsync();

        StartupBackfills.BackfillThumbnails(t.Db);

        Assert.Equal(CategoryCovers.Url("infra"), (await t.Db.Requests.SingleAsync()).ThumbnailUrl);
    }
}
