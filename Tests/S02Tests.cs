namespace Tests;

public class S02Tests
{
    [Fact]
    public void Site_css_gives_dark_mode_heading_picker_items_readable_colour()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "wwwroot", "css", "site.css")))
            dir = Path.GetDirectoryName(dir);
        var css = File.ReadAllText(Path.Combine(dir!, "wwwroot", "css", "site.css"));

        Assert.Contains(":root[data-theme=\"dark\"] .ql-toolbar.ql-snow .ql-picker-item { color: var(--kb-text); }", css);
        Assert.Contains(":root[data-theme=\"dark\"] .ql-toolbar.ql-snow .ql-picker-item.ql-selected { color: var(--kb-accent); }", css);
    }
}
