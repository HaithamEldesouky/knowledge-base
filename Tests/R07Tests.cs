namespace Tests;

/// <summary>#250: dark-mode overrides lift .btn-outline-primary, the active view-toggle button
/// and the .kb-initial card letter to 4.5:1 — a CSS-only check, like L20.</summary>
public class R07Tests
{
    [Fact]
    public void Site_css_lifts_outline_primary_viewtoggle_and_initial_contrast_in_dark_mode()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "wwwroot", "css", "site.css")))
            dir = Path.GetDirectoryName(dir);
        var css = File.ReadAllText(Path.Combine(dir!, "wwwroot", "css", "site.css"));

        Assert.Contains(":root[data-theme=\"dark\"] .btn-outline-primary { color: var(--kb-link); border-color: var(--kb-link); }", css);
        Assert.Contains(":root[data-theme=\"dark\"] .kb-viewtoggle button.active { background: var(--kb-primary-dark); }", css);
        Assert.Contains(":root[data-theme=\"dark\"] .kb-card-media:not(.script) .kb-initial { color: var(--kb-link); opacity: 1; }", css);
    }
}
