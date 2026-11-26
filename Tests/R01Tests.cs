namespace Tests;

public class R01Tests
{
    [Fact]
    public void Site_css_gives_bullet_lists_a_disc_marker_and_keeps_ordered_lists_numbered()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "wwwroot", "css", "site.css")))
            dir = Path.GetDirectoryName(dir);
        var css = File.ReadAllText(Path.Combine(dir!, "wwwroot", "css", "site.css"));

        // V01 replaced the list-style-type markers with the editor's own model, so the marker is the
        // generated content and the number is a counter — same two guarantees, drawn differently.
        Assert.Contains(".kb-content li[data-list=\"bullet\"]::before { content: \"\\2022\"; }", css);
        Assert.Contains(".kb-content li[data-list=\"ordered\"]::before { content: counter(kb-list-0, decimal) \". \"; }", css);
    }
}
