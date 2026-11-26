using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

/// <summary>R17: a Quill callout and a Quill code block keep their format through export then re-import, instead of
/// coming back as plain paragraphs — the export's "Callout"/"CodeBlock" Word paragraph styles are mapped back to the
/// editor's own markup on import.</summary>
public class R17Tests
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

    [Fact]
    public async Task A_callout_comes_back_as_a_callout_not_a_plain_paragraph()
    {
        using var k = new Kit();
        var sol = new Solution
        {
            Title = "Watch out", Category = "Ops", Summary = "s",
            ContentHtml = "<p>Before.</p><div class=\"kb-callout\">Mind the gap.</div><p>After.</p>",
        };
        k.Db.Db.Solutions.Add(sol);
        await k.Db.Db.SaveChangesAsync();

        var (zip, _) = await k.Transfer.ExportAsync("Solution", sol.Id) ?? throw new InvalidOperationException("nothing exported");
        var result = await k.ImportAsync("Solution", zip, "watch-out.zip");

        var html = result.Values["ContentHtml"];
        Assert.Contains("class=\"kb-callout\"", html);
        Assert.Contains("Mind the gap.", html);
    }

    [Fact]
    public async Task A_quill_code_block_comes_back_as_a_code_block_not_a_plain_paragraph()
    {
        using var k = new Kit();
        var sol = new Solution
        {
            Title = "Restart script", Category = "Ops", Summary = "s",
            ContentHtml = "<p>Run:</p><div class=\"ql-code-block-container\">"
                + "<div class=\"ql-code-block\">systemctl stop app</div>"
                + "<div class=\"ql-code-block\">systemctl start app</div></div>",
        };
        k.Db.Db.Solutions.Add(sol);
        await k.Db.Db.SaveChangesAsync();

        var (zip, _) = await k.Transfer.ExportAsync("Solution", sol.Id) ?? throw new InvalidOperationException("nothing exported");
        var result = await k.ImportAsync("Solution", zip, "restart-script.zip");

        var html = result.Values["ContentHtml"];
        Assert.Contains("class=\"ql-code-block-container\"", html);
        Assert.Contains("systemctl stop app", html);
        Assert.Contains("systemctl start app", html);
    }
}
