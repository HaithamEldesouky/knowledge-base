using System.Text.RegularExpressions;

namespace Tests;

/// <summary>The list counters in site.css: created once on the list, only adjusted by its items. An item
/// that used counter-reset opened its own counter, so after a bullet run a numbered run kept counting
/// (3., 4.) and an indented numbered sub-list never restarted — #327's retest found both in Chromium.</summary>
public class ListCounterCssTests
{
    private static readonly Regex ListItemRule = new(@"\.kb-content li\[data-list\][^{]*\{[^}]*\}");

    private static string SiteCss()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "wwwroot", "css", "site.css")))
            dir = Path.GetDirectoryName(dir);
        return File.ReadAllText(Path.Combine(dir!, "wwwroot", "css", "site.css"));
    }

    [Fact]
    public void List_items_clear_counters_with_counter_set_never_counter_reset()
    {
        var css = SiteCss();

        var rules = ListItemRule.Matches(css).Select(m => m.Value).ToList();

        Assert.NotEmpty(rules);
        Assert.DoesNotContain(rules, r => r.Contains("counter-reset"));
        Assert.Contains(rules, r => r.Contains(":not([data-list=\"ordered\"])") && r.Contains("counter-set: kb-list-0"));
    }

    [Fact]
    public void Every_indent_level_restarts_after_a_non_ordered_item_and_clears_the_levels_below()
    {
        var css = SiteCss();

        for (var level = 1; level <= 7; level++)
        {
            Assert.Contains($".kb-content li[data-list].ql-indent-{level} {{ padding-left:", css);
            Assert.Matches($@"\.kb-content li\[data-list\]\.ql-indent-{level} \{{[^}}]*counter-set: kb-list-{level + 1}\b", css);
            Assert.Matches($@"\.kb-content li\[data-list\]:not\(\[data-list=""ordered""\]\)\.ql-indent-{level} \{{ counter-set: kb-list-{level}\b", css);
        }
    }

    [Fact]
    public void The_list_itself_creates_the_counters()
    {
        var css = SiteCss();

        Assert.Matches(@"\.kb-content ol, \.kb-content ul \{[^}]*counter-reset: kb-list-0 kb-list-1", css);
    }
}
