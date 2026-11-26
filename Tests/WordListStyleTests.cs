using System.IO.Compression;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

/// <summary>Word shows each list the way the page does. A numbered sub-level was written as 1. 2. while the
/// page shows a. b. (and i. ii. one level further), and a checklist lost its ☐/☑ and became plain bullets —
/// both found in the v2.3 retest. A checklist now travels as its boxes in the item text and comes back as
/// checked/unchecked items on import.</summary>
public class WordListStyleTests
{
    private sealed class Kit : IDisposable
    {
        public TestDb Db { get; } = new(FakeUser.Admin("Root"));
        public FileStorageService Storage { get; } = new(new TempEnv(), NullLogger<FileStorageService>.Instance);
        public ArticleTransferService Transfer { get; }
        public Kit() { Transfer = new ArticleTransferService(Db.Db, Storage, new HtmlSanitizerService()); }
        public void Dispose() => Db.Dispose();
    }

    private sealed record WordItem(string Text, string? Format, string? Marker);

    private static async Task<byte[]> ExportAsync(Kit k, string html)
    {
        var sol = new Solution { Title = "Lists", Category = "Ops", Summary = "s", ContentHtml = html };
        k.Db.Db.Solutions.Add(sol);
        await k.Db.Db.SaveChangesAsync();
        var (zip, _) = await k.Transfer.ExportAsync("Solution", sol.Id) ?? throw new InvalidOperationException("nothing exported");
        return zip;
    }

    /// <summary>Each paragraph of the exported Word file: its text, and for a list paragraph the numbering format
    /// and marker text Word draws at its level (null for a plain paragraph).</summary>
    private static List<WordItem> Paragraphs(byte[] zip)
    {
        using var archive = new ZipArchive(new MemoryStream(zip));
        var docx = new MemoryStream();
        using (var entry = archive.Entries.Single(e => e.Name.EndsWith(".docx")).Open()) entry.CopyTo(docx);
        using var doc = WordprocessingDocument.Open(docx, false);
        var numbering = doc.MainDocumentPart!.NumberingDefinitionsPart?.Numbering;

        Level? LevelOf(int numId, int ilvl)
        {
            var num = numbering!.Elements<NumberingInstance>().Single(n => n.NumberID!.Value == numId);
            var abstractNum = numbering.Elements<AbstractNum>().Single(a => a.AbstractNumberId!.Value == num.AbstractNumId!.Val!.Value);
            return abstractNum.Elements<Level>().Single(l => l.LevelIndex!.Value == ilvl);
        }

        return doc.MainDocumentPart.Document.Body!.Descendants<Paragraph>().Select(p =>
        {
            var numPr = p.ParagraphProperties?.NumberingProperties;
            if (numPr?.NumberingId?.Val is null) return new WordItem(p.InnerText, null, null);
            var level = LevelOf(numPr.NumberingId.Val.Value, numPr.NumberingLevelReference?.Val?.Value ?? 0);
            return new WordItem(p.InnerText, level?.NumberingFormat?.Val?.ToString(), level?.LevelText?.Val?.Value);
        }).ToList();
    }

    private static async Task<string> ReimportAsync(Kit k, byte[] zip)
    {
        var result = await k.Transfer.ImportAsync("Solution", new FormFile(new MemoryStream(zip), 0, zip.Length, "file", "lists.zip"));
        return result.Values["ContentHtml"] ?? "";
    }

    private const string Nested =
        "<ol><li data-list=\"ordered\">one</li>" +
        "<li data-list=\"ordered\" class=\"ql-indent-1\">one-a</li>" +
        "<li data-list=\"ordered\" class=\"ql-indent-2\">one-a-i</li>" +
        "<li data-list=\"ordered\" class=\"ql-indent-3\">one-a-i-1</li>" +
        "<li data-list=\"ordered\" class=\"ql-indent-1\">one-b</li>" +
        "<li data-list=\"ordered\">two</li></ol>";

    private const string Checklist =
        "<p>Before you start:</p><ol><li data-list=\"unchecked\">Back up the database</li>" +
        "<li data-list=\"checked\">Tell the users</li><li data-list=\"unchecked\">Stop the service</li></ol>";

    [Fact]
    public async Task Numbered_sub_levels_use_the_pages_markers_in_word()
    {
        using var k = new Kit();

        var items = Paragraphs(await ExportAsync(k, Nested));

        Assert.Equal("decimal", items.Single(i => i.Text == "one").Format);
        Assert.Equal("lowerLetter", items.Single(i => i.Text == "one-a").Format);
        Assert.Equal("lowerLetter", items.Single(i => i.Text == "one-b").Format);
        Assert.Equal("lowerRoman", items.Single(i => i.Text == "one-a-i").Format);
        Assert.Equal("decimal", items.Single(i => i.Text == "one-a-i-1").Format);
        Assert.Equal("decimal", items.Single(i => i.Text == "two").Format);
    }

    [Fact]
    public async Task Numbered_sub_levels_still_round_trip_as_numbered_and_indented()
    {
        using var k = new Kit();

        var html = await ReimportAsync(k, await ExportAsync(k, Nested));

        Assert.Contains("<li data-list=\"ordered\">one</li>", html);
        Assert.Contains("<li data-list=\"ordered\" class=\"ql-indent-1\">one-a</li>", html);
        Assert.Contains("<li data-list=\"ordered\" class=\"ql-indent-2\">one-a-i</li>", html);
        Assert.Contains("<li data-list=\"ordered\" class=\"ql-indent-3\">one-a-i-1</li>", html);
        Assert.Contains("<li data-list=\"ordered\">two</li>", html);
    }

    [Fact]
    public async Task A_checklist_shows_its_boxes_in_word_never_a_number()
    {
        using var k = new Kit();

        var items = Paragraphs(await ExportAsync(k, Checklist));

        var backUp = items.Single(i => i.Text.EndsWith("Back up the database"));
        var tell = items.Single(i => i.Text.EndsWith("Tell the users"));
        Assert.Equal("☐ Back up the database", backUp.Text);
        Assert.Equal("☑ Tell the users", tell.Text);
        Assert.Equal("☐ Stop the service", items.Single(i => i.Text.EndsWith("Stop the service")).Text);
        Assert.All(new[] { backUp, tell }, i => Assert.Equal("bullet", i.Format));
    }

    [Fact]
    public async Task Every_numbering_definition_in_the_word_file_has_its_own_id()
    {
        using var k = new Kit();

        var zip = await ExportAsync(k, Nested + Checklist + "<ol><li data-list=\"bullet\">dot</li></ol>");
        using var archive = new ZipArchive(new MemoryStream(zip));
        var docx = new MemoryStream();
        using (var entry = archive.Entries.Single(e => e.Name.EndsWith(".docx")).Open()) entry.CopyTo(docx);
        using var doc = WordprocessingDocument.Open(docx, false);
        var ids = doc.MainDocumentPart!.NumberingDefinitionsPart!.Numbering.Elements<AbstractNum>()
            .Select(a => a.AbstractNumberId!.Value).ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public async Task A_checklist_round_trips_as_checked_and_unchecked_items()
    {
        using var k = new Kit();

        var html = await ReimportAsync(k, await ExportAsync(k, Checklist));

        Assert.Contains("<li data-list=\"unchecked\">Back up the database</li>", html);
        Assert.Contains("<li data-list=\"checked\">Tell the users</li>", html);
        Assert.Contains("<li data-list=\"unchecked\">Stop the service</li>", html);
        Assert.DoesNotContain("☐", html);
        Assert.DoesNotContain("☑", html);
    }

    [Fact]
    public async Task Bullets_numbers_and_a_checklist_in_one_list_each_keep_their_kind()
    {
        using var k = new Kit();

        var zip = await ExportAsync(k,
            "<ol><li data-list=\"bullet\">dot</li><li data-list=\"unchecked\">box</li>" +
            "<li data-list=\"checked\">ticked</li><li data-list=\"ordered\">first</li></ol>");
        var items = Paragraphs(zip);
        var html = await ReimportAsync(k, zip);

        Assert.Equal("bullet", items.Single(i => i.Text == "dot").Format);
        Assert.Equal("decimal", items.Single(i => i.Text == "first").Format);
        Assert.Equal("☐ box", items.Single(i => i.Text.EndsWith("box")).Text);
        Assert.Contains("<li data-list=\"bullet\">dot</li>", html);
        Assert.Contains("<li data-list=\"unchecked\">box</li>", html);
        Assert.Contains("<li data-list=\"checked\">ticked</li>", html);
        Assert.Contains("<li data-list=\"ordered\">first</li>", html);
    }

    [Fact]
    public async Task Text_that_merely_contains_a_box_is_left_alone()
    {
        using var k = new Kit();

        var html = await ReimportAsync(k, await ExportAsync(k,
            "<ol><li data-list=\"bullet\">Tick ☑ when done</li></ol>"));

        Assert.Contains("<li data-list=\"bullet\">Tick ☑ when done</li>", html);
    }
}
