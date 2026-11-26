using ITKnowledgeBase.Services;

namespace Tests;

/// <summary>R14: the table editor marks whichever cell had focus with
/// class="ql-cell-focused"; that's a transient editing state, not content, so the
/// sanitiser strips it on save instead of baking a highlighted cell into Details.</summary>
public class R14Tests
{
    [Fact]
    public void Sanitize_strips_cell_focused_class()
    {
        var san = new HtmlSanitizerService();

        var result = san.Sanitize("<table><tr><td class=\"ql-cell-focused\">A</td><td>B</td></tr></table>");

        Assert.DoesNotContain("ql-cell-focused", result);
    }

    [Fact]
    public void Sanitize_keeps_other_classes_on_the_same_cell()
    {
        var san = new HtmlSanitizerService();

        var result = san.Sanitize("<table><tr><td class=\"ql-align-center ql-cell-focused\">A</td></tr></table>");

        Assert.Contains("ql-align-center", result);
        Assert.DoesNotContain("ql-cell-focused", result);
    }
}
