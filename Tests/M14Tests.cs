namespace Tests;

/// <summary>
/// M14: the Quill editor must get dark-mode background and text colours. The stylesheet is
/// the whole fix, so the check reads site.css and looks for the dark-theme editor rule.
/// </summary>
public class M14Tests
{
    private static string SiteCss()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "wwwroot", "css", "site.css")))
            dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "wwwroot", "css", "site.css"));
    }

    [Fact]
    public void Dark_theme_sets_editor_background_and_text_colour()
    {
        var css = SiteCss();

        var start = css.IndexOf(":root[data-theme=\"dark\"] .kb-editor", StringComparison.Ordinal);
        Assert.True(start >= 0, "no dark-theme rule for .kb-editor");
        var rule = css.Substring(start, css.IndexOf('}', start) - start);

        Assert.Contains(".ql-container.ql-snow", rule);
        Assert.Contains("background: var(--kb-surface)", rule);
        Assert.Contains("color: var(--kb-text)", rule);
    }
}
