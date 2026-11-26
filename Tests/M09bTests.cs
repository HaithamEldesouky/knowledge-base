using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

/// <summary>A corrupt .docx is refused with a friendly message, not an unhandled exception.</summary>
public class M09bTests
{
    [Fact]
    public async Task Import_corrupt_docx_is_refused_with_friendly_message()
    {
        using var db = new TestDb(FakeUser.Admin("Root"));
        var storage = new FileStorageService(new TempEnv(), NullLogger<FileStorageService>.Instance);
        var transfer = new ArticleTransferService(db.Db, storage, new HtmlSanitizerService());
        var bytes = System.Text.Encoding.UTF8.GetBytes("this is not a word file at all");
        IFormFile file = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "broken.docx");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => transfer.ImportAsync("Solution", file));

        Assert.Contains("damaged", ex.Message);
    }
}
