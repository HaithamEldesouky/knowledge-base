using System.IO;
using Xunit;

namespace Tests;

/// <summary>R23: at phone width the stacked Audit rows must show which value is which — small
/// "Last edited" / "Owner" labels that only appear once the table collapses to stacked rows.</summary>
public class R23Tests
{
    private static string RepoRoot()
    {
        var dir = Directory.GetCurrentDirectory();
        while (dir != null && !File.Exists(Path.Combine(dir, "ITKnowledgeBase.csproj")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("repo root not found from " + Directory.GetCurrentDirectory());
    }

    [Fact]
    public void Audit_index_marks_last_updated_and_owner_cells_with_a_label()
    {
        var markup = File.ReadAllText(Path.Combine(RepoRoot(), "Pages", "Audit", "Index.cshtml"));

        Assert.Contains("kb-cell-label\">Last edited:", markup);
        Assert.Contains("kb-cell-label\">Owner:", markup);
    }

    [Fact]
    public void Site_css_hides_the_audit_cell_labels_except_at_phone_width()
    {
        var css = File.ReadAllText(Path.Combine(RepoRoot(), "wwwroot", "css", "site.css"));

        // Hidden by default …
        Assert.Contains(".kb-cell-label { display: none; }", css);
        // … and shown only inside the stacked-row phone breakpoint.
        Assert.Contains(".kb-history-stack .kb-cell-label { display: inline;", css);
    }
}
