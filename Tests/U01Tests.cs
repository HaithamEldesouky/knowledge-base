using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

/// <summary>U01: a numbered list written straight under a bulleted one is stored by the editor as a single
/// &lt;ol&gt; holding both kinds of item. Export must split it into a run per kind, so a round trip
/// export → import keeps the bullets bullets and the numbers numbers (follow-up of S01, which only covered a
/// list whose items were all of one kind).</summary>
public class U01Tests
{
    private sealed class Kit : IDisposable
    {
        public TestDb Db { get; } = new(FakeUser.Admin("Root"));
        public FileStorageService Storage { get; } = new(new TempEnv(), NullLogger<FileStorageService>.Instance);
        public ArticleTransferService Transfer { get; }
        public Kit() { Transfer = new ArticleTransferService(Db.Db, Storage, new HtmlSanitizerService()); }
        public void Dispose() => Db.Dispose();

        public Task<ImportResult> ImportAsync(string type, byte[] bytes, string fileName) =>
            Transfer.ImportAsync(type, AsFormFile(bytes, fileName));
    }

    private static IFormFile AsFormFile(byte[] bytes, string fileName) =>
        new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", fileName);

    private async Task<string> RoundTripAsync(Kit k, string contentHtml)
    {
        var sol = new Solution { Title = "Mixed list", Category = "Ops", Summary = "s", ContentHtml = contentHtml };
        k.Db.Db.Solutions.Add(sol);
        await k.Db.Db.SaveChangesAsync();

        var (zip, _) = await k.Transfer.ExportAsync("Solution", sol.Id) ?? throw new InvalidOperationException("nothing exported");
        var result = await k.ImportAsync("Solution", zip, "mixed-list.zip");
        return result.Values["ContentHtml"] ?? "";
    }

    [Fact]
    public async Task A_bulleted_run_above_a_numbered_run_keeps_both_kinds()
    {
        using var k = new Kit();

        var html = await RoundTripAsync(k,
            "<p>Steps:</p><ol>" +
            "<li data-list=\"bullet\">one</li><li data-list=\"bullet\">two</li>" +
            "<li data-list=\"ordered\">first</li><li data-list=\"ordered\">second</li></ol>");

        Assert.Contains("<li data-list=\"bullet\">one</li>", html);
        Assert.Contains("<li data-list=\"bullet\">two</li>", html);
        Assert.Contains("<li data-list=\"ordered\">first</li>", html);
        Assert.Contains("<li data-list=\"ordered\">second</li>", html);
    }

    [Fact]
    public async Task A_numbered_run_above_a_bulleted_run_keeps_both_kinds()
    {
        using var k = new Kit();

        var html = await RoundTripAsync(k,
            "<ol><li data-list=\"ordered\">first</li>" +
            "<li data-list=\"bullet\">one</li><li data-list=\"bullet\">two</li></ol>");

        Assert.Contains("<li data-list=\"ordered\">first</li>", html);
        Assert.Contains("<li data-list=\"bullet\">one</li>", html);
        Assert.Contains("<li data-list=\"bullet\">two</li>", html);
    }

    [Fact]
    public async Task An_item_without_a_data_list_marker_counts_as_numbered()
    {
        using var k = new Kit();

        var html = await RoundTripAsync(k,
            "<ol><li data-list=\"bullet\">one</li><li>plain</li></ol>");

        Assert.Contains("<li data-list=\"bullet\">one</li>", html);
        Assert.Contains("<li data-list=\"ordered\">plain</li>", html);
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
    public async Task A_list_of_one_kind_is_unchanged_by_the_split()
    {
        using var k = new Kit();

        var html = await RoundTripAsync(k,
            "<ol><li data-list=\"bullet\">one</li><li data-list=\"bullet\">two</li></ol>");

        Assert.Contains("<li data-list=\"bullet\">one</li>", html);
        Assert.Contains("<li data-list=\"bullet\">two</li>", html);
        Assert.DoesNotContain("data-list=\"ordered\"", html);
    }
}
