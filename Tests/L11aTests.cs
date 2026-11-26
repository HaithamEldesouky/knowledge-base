namespace Tests;

public class L11aTests
{
    [Fact]
    public void Site_css_styles_quill_code_blocks_on_details_pages()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "wwwroot", "css", "site.css")))
            dir = Path.GetDirectoryName(dir);
        var css = File.ReadAllText(Path.Combine(dir!, "wwwroot", "css", "site.css"));

        Assert.Contains(".kb-content .ql-code-block-container {", css);
    }
}
