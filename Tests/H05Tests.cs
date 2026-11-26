using ITKnowledgeBase.Services;
using Xunit;

namespace Tests;

/// <summary>H05: a table saved from the editor must survive the save path, so the editor
/// can rebuild it on reopen — its cells, a merged cell and the text after it. The reload
/// itself (wwwroot/js/kb-editor.js) runs in the browser and was checked there by hand.</summary>
public class H05Tests
{
    // What quill-table-better writes for a 2-row table whose first row is one merged cell.
    private const string EditorTable =
        "<p>before</p>" +
        "<table style=\"width: 100%\" class=\"ql-table-better\">" +
        "<temporary class=\"ql-table-temporary\" style=\"width: 100%\" data-class=\"ql-table-better\"><br></temporary>" +
        "<tbody>" +
        "<tr><td data-row=\"row-a\" colspan=\"2\"><p class=\"ql-table-block\" data-cell=\"cell-1\">Merged</p></td></tr>" +
        "<tr><td data-row=\"row-b\"><p class=\"ql-table-block\" data-cell=\"cell-2\">A2</p></td>" +
        "<td data-row=\"row-b\"><p class=\"ql-table-block\" data-cell=\"cell-3\">B2</p></td></tr>" +
        "</tbody></table>" +
        "<p>after</p>";

    [Fact]
    public void Sanitize_keeps_an_editor_table_and_the_text_after_it()
    {
        var html = new HtmlSanitizerService().Sanitize(EditorTable)!;

        Assert.Contains("class=\"ql-table-better\"", html);
        Assert.Equal(2, html.Split("<tr").Length - 1);
        Assert.Equal(3, html.Split("<td").Length - 1);
        Assert.Contains("colspan=\"2\"", html);
        Assert.Contains("<p class=\"ql-table-block\">Merged</p>", html);
        Assert.Contains("<p class=\"ql-table-block\">A2</p>", html);
        Assert.Contains("<p class=\"ql-table-block\">B2</p>", html);
        Assert.True(html.IndexOf("</table>") < html.IndexOf("<p>after</p>"));
    }
}
