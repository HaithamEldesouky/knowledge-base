using System.IO.Compression;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

/// <summary>#242 (R03): a code block made in the editor (Quill's <c>ql-code-block-container</c>) exports with the
/// same CodeBlock Word style a plain &lt;pre&gt;/&lt;code&gt; block already gets — one paragraph per line.</summary>
public class R03Tests
{
    private sealed class Kit : IDisposable
    {
        public TestDb Db { get; } = new(FakeUser.Admin("Root"));
        public FileStorageService Storage { get; } = new(new TempEnv(), NullLogger<FileStorageService>.Instance);
        public ArticleTransferService Transfer { get; }
        public Kit() { Transfer = new ArticleTransferService(Db.Db, Storage, new HtmlSanitizerService()); }
        public void Dispose() => Db.Dispose();
    }

    private static byte[] DocxOf(byte[] zip)
    {
        using var archive = new ZipArchive(new MemoryStream(zip));
        using var docStream = new MemoryStream();
        using (var s = archive.GetEntry("article.docx")!.Open()) s.CopyTo(docStream);
        return docStream.ToArray();
    }

    [Fact]
    public async Task A_quill_code_block_exports_one_paragraph_per_line_in_the_CodeBlock_style()
    {
        using var k = new Kit();
        var sol = new Solution
        {
            Title = "DNS script", Category = "Network", Summary = "s",
            ContentHtml = "<p>Run this:</p>" +
                "<div class=\"ql-code-block-container\">" +
                "<div class=\"ql-code-block\">nslookup dc01</div>" +
                "<div class=\"ql-code-block\">ping dc01</div>" +
                "</div>",
        };
        k.Db.Db.Solutions.Add(sol);
        await k.Db.Db.SaveChangesAsync();

        var exported = await k.Transfer.ExportAsync("Solution", sol.Id) ?? throw new InvalidOperationException("nothing exported");

        using var doc = WordprocessingDocument.Open(new MemoryStream(DocxOf(exported.Bytes)), false);
        var main = doc.MainDocumentPart!;
        var style = main.StyleDefinitionsPart!.Styles!.Elements<Style>().Single(s => s.StyleId == "CodeBlock");
        Assert.Equal(StyleValues.Paragraph, style.Type!.Value);

        var codeParagraphs = main.Document!.Body!.Elements<Paragraph>()
            .Where(p => p.ParagraphProperties?.ParagraphStyleId?.Val?.Value == "CodeBlock")
            .ToList();

        Assert.Equal(2, codeParagraphs.Count);
        Assert.Equal("nslookup dc01", codeParagraphs[0].InnerText);
        Assert.Equal("ping dc01", codeParagraphs[1].InnerText);
    }
}
