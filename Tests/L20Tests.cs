namespace Tests;

public class L20Tests
{
    [Fact]
    public void Site_css_darkens_tables_and_lifts_link_and_button_contrast()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "wwwroot", "css", "site.css")))
            dir = Path.GetDirectoryName(dir);
        var css = File.ReadAllText(Path.Combine(dir!, "wwwroot", "css", "site.css"));

        Assert.Contains(":root[data-theme=\"dark\"] .table {", css);
        Assert.Contains("--bs-table-bg: transparent", css);
        Assert.Contains(":root[data-theme=\"dark\"] .btn-kb { background: #2563eb", css);
        Assert.Contains(":root[data-theme=\"dark\"] .btn-outline-danger { color: #fca5a5", css);
    }
}
