using System.IO.Compression;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

/// <summary>Word export writes a code block and a callout in their own paragraph styles, so import can restore them.</summary>
public class L11bTests
{
    [Fact]
    public async Task Export_writes_code_blocks_and_callouts_in_their_styles()
    {
        using var db = new TestDb(FakeUser.Admin("Root"));
        var storage = new FileStorageService(new TempEnv(), NullLogger<FileStorageService>.Instance);
        var transfer = new ArticleTransferService(db.Db, storage, new HtmlSanitizerService());
        var sol = new Solution
        {
            Title = "Styles", Category = "Network", Summary = "s",
            ContentHtml = "<p>plain</p><pre class=\"ql-syntax\">line1\nline2</pre><div class=\"kb-callout warning\">careful now</div>",
        };
        db.Db.Solutions.Add(sol);
        await db.Db.SaveChangesAsync();

        var (zip, _) = (await transfer.ExportAsync("Solution", sol.Id))!.Value;

        using var archive = new ZipArchive(new MemoryStream(zip));
        using var docx = new MemoryStream();
        using (var s = archive.Entries.First(e => e.FullName.EndsWith(".docx")).Open()) s.CopyTo(docx);
        using var word = WordprocessingDocument.Open(docx, false);
        var paragraphs = word.MainDocumentPart!.Document.Body!.Descendants<Paragraph>().ToList();
        string? StyleOf(string text) => paragraphs.First(p => p.InnerText.Contains(text)).ParagraphProperties?.ParagraphStyleId?.Val?.Value;
        Assert.Equal("CodeBlock", StyleOf("line1"));
        Assert.Equal("Callout", StyleOf("careful now"));
        Assert.Null(StyleOf("plain"));
    }
}
