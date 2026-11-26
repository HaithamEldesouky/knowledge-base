using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

/// <summary>R16: a bulleted list survives export then re-import as a bullet, not a numbered list — the converter's
/// plain &lt;ul&gt;/&lt;ol&gt; output is mapped to our stored &lt;ol&gt;/&lt;li data-list="..."&gt; shape.</summary>
public class R16Tests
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
    public async Task A_bulleted_list_comes_back_as_a_bullet_not_a_numbered_item()
    {
        using var k = new Kit();
        var sol = new Solution
        {
            Title = "Backup checklist", Category = "Ops", Summary = "s",
            ContentHtml = "<p>Steps:</p><ul><li data-list=\"bullet\">one</li><li data-list=\"bullet\">two</li></ul>",
        };
        k.Db.Db.Solutions.Add(sol);
        await k.Db.Db.SaveChangesAsync();

        var (zip, _) = await k.Transfer.ExportAsync("Solution", sol.Id) ?? throw new InvalidOperationException("nothing exported");
        var result = await k.ImportAsync("Solution", zip, "backup-checklist.zip");

        var html = result.Values["ContentHtml"];
        Assert.Contains("<li data-list=\"bullet\">one</li>", html);
        Assert.Contains("<li data-list=\"bullet\">two</li>", html);
        Assert.DoesNotContain("data-list=\"ordered\"", html);
    }

    [Fact]
    public async Task A_numbered_list_still_comes_back_numbered()
    {
        using var k = new Kit();
        var sol = new Solution
        {
            Title = "Setup order", Category = "Ops", Summary = "s",
            ContentHtml = "<p>Order:</p><ol><li data-list=\"ordered\">first</li><li data-list=\"ordered\">second</li></ol>",
        };
        k.Db.Db.Solutions.Add(sol);
        await k.Db.Db.SaveChangesAsync();

        var (zip, _) = await k.Transfer.ExportAsync("Solution", sol.Id) ?? throw new InvalidOperationException("nothing exported");
        var result = await k.ImportAsync("Solution", zip, "setup-order.zip");

        var html = result.Values["ContentHtml"];
        Assert.Contains("<li data-list=\"ordered\">first</li>", html);
        Assert.Contains("<li data-list=\"ordered\">second</li>", html);
        Assert.DoesNotContain("data-list=\"bullet\"", html);
    }
}
