using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

/// <summary>V01: one rendering model for every list kind. The editor stores every list as a single
/// &lt;ol&gt; whose items carry <c>data-list="bullet|ordered|checked|unchecked"</c> and, for a sub-level,
/// <c>class="ql-indent-N"</c>. Export must hand Word the plain, nested lists it understands, and import must
/// read that back into the stored shape — for every kind, mixed runs and indented items alike (the page side
/// of the same model is the <c>.kb-content</c> list rules in site.css, guarded by R01Tests).</summary>
public class V01Tests
{
    private sealed class Kit : IDisposable
    {
        public TestDb Db { get; } = new(FakeUser.Admin("Root"));
        public FileStorageService Storage { get; } = new(new TempEnv(), NullLogger<FileStorageService>.Instance);
        public ArticleTransferService Transfer { get; }
        public Kit() { Transfer = new ArticleTransferService(Db.Db, Storage, new HtmlSanitizerService()); }
        public void Dispose() => Db.Dispose();
    }

    private static IFormFile AsFormFile(byte[] bytes, string fileName) =>
        new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", fileName);

    /// <summary>Store a body, export it and import the zip back: the content HTML the Create form would be filled with.</summary>
    private static async Task<string> RoundTripAsync(Kit k, string contentHtml)
    {
        var sol = new Solution { Title = "Lists", Category = "Ops", Summary = "s", ContentHtml = contentHtml };
        k.Db.Db.Solutions.Add(sol);
        await k.Db.Db.SaveChangesAsync();

        var (zip, _) = await k.Transfer.ExportAsync("Solution", sol.Id) ?? throw new InvalidOperationException("nothing exported");
        var result = await k.Transfer.ImportAsync("Solution", AsFormFile(zip, "lists.zip"));
        return result.Values["ContentHtml"] ?? "";
    }

    [Fact]
    public async Task A_bullet_only_list_comes_back_as_bullets()
    {
        using var k = new Kit();

        var html = await RoundTripAsync(k, "<ol><li data-list=\"bullet\">one</li><li data-list=\"bullet\">two</li></ol>");

        Assert.Contains("<li data-list=\"bullet\">one</li>", html);
        Assert.Contains("<li data-list=\"bullet\">two</li>", html);
        Assert.DoesNotContain("data-list=\"ordered\"", html);
    }

    [Fact]
    public async Task A_numbered_only_list_comes_back_numbered()
    {
        using var k = new Kit();

        var html = await RoundTripAsync(k, "<ol><li data-list=\"ordered\">first</li><li data-list=\"ordered\">second</li></ol>");

        Assert.Contains("<li data-list=\"ordered\">first</li>", html);
        Assert.Contains("<li data-list=\"ordered\">second</li>", html);
        Assert.DoesNotContain("data-list=\"bullet\"", html);
    }

    [Fact]
    public async Task A_numbered_run_under_a_bulleted_one_is_numbered_from_one()
    {
        using var k = new Kit();

        var html = await RoundTripAsync(k,
            "<ol><li data-list=\"bullet\">one</li><li data-list=\"bullet\">two</li>" +
            "<li data-list=\"ordered\">first</li><li data-list=\"ordered\">second</li></ol>");

        Assert.Contains("<li data-list=\"bullet\">one</li>", html);
        Assert.Contains("<li data-list=\"bullet\">two</li>", html);
        Assert.Contains("<li data-list=\"ordered\">first</li>", html);
        Assert.Contains("<li data-list=\"ordered\">second</li>", html);
    }

    [Fact]
    public async Task A_second_numbered_run_restarts_after_the_bullets_between_them()
    {
        using var k = new Kit();

        var html = await RoundTripAsync(k,
            "<ol><li data-list=\"ordered\">first</li>" +
            "<li data-list=\"bullet\">one</li>" +
            "<li data-list=\"ordered\">again</li></ol>");

        Assert.Contains("<li data-list=\"ordered\">first</li>", html);
        Assert.Contains("<li data-list=\"bullet\">one</li>", html);
        Assert.Contains("<li data-list=\"ordered\">again</li>", html);
    }

    [Fact]
    public async Task A_checklist_item_comes_back_checked_or_unchecked_never_numbered()
    {
        using var k = new Kit();

        var html = await RoundTripAsync(k,
            "<ol><li data-list=\"checked\">done</li><li data-list=\"unchecked\">todo</li>" +
            "<li data-list=\"ordered\">first</li></ol>");

        // Since the v2.3 retest a checklist keeps its boxes in Word (WordListStyleTests), so it comes back as one.
        Assert.Contains("<li data-list=\"checked\">done</li>", html);
        Assert.Contains("<li data-list=\"unchecked\">todo</li>", html);
        Assert.Contains("<li data-list=\"ordered\">first</li>", html);
    }

    [Fact]
    public async Task A_sub_item_under_a_bullet_keeps_its_indent()
    {
        using var k = new Kit();

        var html = await RoundTripAsync(k,
            "<ol><li data-list=\"bullet\">one</li>" +
            "<li data-list=\"bullet\" class=\"ql-indent-1\">under one</li>" +
            "<li data-list=\"bullet\">two</li></ol>");

        Assert.Contains("<li data-list=\"bullet\">one</li>", html);
        Assert.Contains("<li data-list=\"bullet\" class=\"ql-indent-1\">under one</li>", html);
        Assert.Contains("<li data-list=\"bullet\">two</li>", html);
    }

    [Fact]
    public async Task A_sub_item_under_a_number_keeps_its_indent_and_its_own_numbering()
    {
        using var k = new Kit();

        var html = await RoundTripAsync(k,
            "<ol><li data-list=\"ordered\">first</li>" +
            "<li data-list=\"ordered\" class=\"ql-indent-1\">under first</li>" +
            "<li data-list=\"ordered\" class=\"ql-indent-1\">also under first</li>" +
            "<li data-list=\"ordered\">second</li></ol>");

        Assert.Contains("<li data-list=\"ordered\">first</li>", html);
        Assert.Contains("<li data-list=\"ordered\" class=\"ql-indent-1\">under first</li>", html);
        Assert.Contains("<li data-list=\"ordered\" class=\"ql-indent-1\">also under first</li>", html);
        Assert.Contains("<li data-list=\"ordered\">second</li>", html);
    }

    [Fact]
    public async Task A_numbered_list_nested_the_plain_way_stays_numbered()
    {
        using var k = new Kit();

        // Pasted (or imported) HTML can already carry a real nested list instead of the editor's flat shape.
        var html = await RoundTripAsync(k,
            "<ol><li>first<ol><li>under first</li></ol></li><li>second</li></ol><p>after</p>");

        Assert.Contains("data-list=\"ordered\">first", html);
        Assert.Contains("data-list=\"ordered\"", html);
        Assert.DoesNotContain("data-list=\"bullet\"", html);
        Assert.Contains("after", html);
    }

    [Fact]
    public void The_editor_only_drops_a_trailing_line_a_block_left_behind()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "wwwroot", "js", "kb-editor.js")))
            dir = Path.GetDirectoryName(dir);
        var js = File.ReadAllText(Path.Combine(dir!, "wwwroot", "js", "kb-editor.js"));

        // A blank paragraph the writer left at the end arrives as a plain newline, a closed block's as a
        // formatted one — so the trim must ask for the format before it deletes the line.
        Assert.Contains("if (last && last.attributes && typeof tail === 'string'", js);
    }

    [Fact]
    public async Task A_re_import_leaves_no_trailing_empty_paragraph()
    {
        using var k = new Kit();

        var html = await RoundTripAsync(k, "<p>Steps:</p><ol><li data-list=\"bullet\">one</li></ol>");

        Assert.DoesNotContain("<p></p>", html);
        Assert.False(html.TrimEnd().EndsWith("<p><br></p>", StringComparison.Ordinal), html);
    }
}
