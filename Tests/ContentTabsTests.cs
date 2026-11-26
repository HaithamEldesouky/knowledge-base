using ITKnowledgeBase.Services;

namespace Tests;

/// <summary>A long body written in Heading 2 sections splits into tabs; a short one stays one page.</summary>
public class ContentTabsTests
{
    [Fact]
    public void Split_makes_an_overview_then_one_tab_per_heading()
    {
        var tabs = ContentTabs.Split("<p>Intro</p><h2>First</h2><p>A</p><table><tr><td>x</td></tr></table><h2>Second</h2><ol><li>B</li></ol>");

        Assert.Equal(new[] { "Overview", "First", "Second" }, tabs.Select(t => t.Title));
        Assert.Equal("<p>Intro</p>", tabs[0].Html);
        Assert.Contains("<table>", tabs[1].Html);
        Assert.DoesNotContain("<h2>", tabs[1].Html);
        Assert.Equal("<ol><li>B</li></ol>", tabs[2].Html);
    }

    [Fact]
    public void Split_skips_an_empty_overview()
    {
        var tabs = ContentTabs.Split("<h2>First</h2><p>A</p><h2>Second</h2><p>B</p>");

        Assert.Equal(new[] { "First", "Second" }, tabs.Select(t => t.Title));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("<p>Just text</p>")]
    [InlineData("<p>Intro</p><h2>Only one</h2><p>A</p>")]
    public void Split_leaves_a_body_with_fewer_than_two_headings_untabbed(string? html)
    {
        Assert.Empty(ContentTabs.Split(html));
    }
}
