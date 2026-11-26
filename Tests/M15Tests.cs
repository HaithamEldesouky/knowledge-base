using System.Text.RegularExpressions;
using Xunit;

namespace Tests;

/// <summary>Guards the dark-mode colours for form help text and the required legend.</summary>
public class M15Tests
{
    [Fact]
    public void Dark_theme_colours_form_text_and_required_legend()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "wwwroot", "css", "site.css")))
            dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);

        var css = File.ReadAllText(Path.Combine(dir!, "wwwroot", "css", "site.css"));

        Assert.Matches(new Regex(
            @":root\[data-theme=""dark""\]\s+\.form-text,\s*:root\[data-theme=""dark""\]\s+\.kb-required-legend\s*\{[^}]*color:"),
            css);
    }
}
