using System.IO.Compression;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

/// <summary>Separate numbered lists each start at 1 in the exported Word file, as they do on the page. The
/// converter continued an &lt;ol&gt;'s numbering from the previous one by default, so after a bulleted list
/// two numbered lists with a paragraph between them read 1, 2, 3, 4 in Word — found in the v2.3 retest.</summary>
public class WordListNumberingTests
{
    private sealed class Kit : IDisposable
    {
        public TestDb Db { get; } = new(FakeUser.Admin("Root"));
        public FileStorageService Storage { get; } = new(new TempEnv(), NullLogger<FileStorageService>.Instance);
        public ArticleTransferService Transfer { get; }
        public Kit() { Transfer = new ArticleTransferService(Db.Db, Storage, new HtmlSanitizerService()); }
        public void Dispose() => Db.Dispose();
    }

    /// <summary>The list paragraphs of the exported Word file, in order: text, numId, level, and whether that
    /// numbering instance restarts at 1 (a startOverride of 1 on the level, or the first instance of its list).</summary>
    private static async Task<List<(string Text, int NumId, int Level, bool Restarts)>> ExportedListsAsync(Kit k, string html)
    {
        var sol = new Solution { Title = "Lists", Category = "Ops", Summary = "s", ContentHtml = html };
        k.Db.Db.Solutions.Add(sol);
        await k.Db.Db.SaveChangesAsync();
        var (zip, _) = await k.Transfer.ExportAsync("Solution", sol.Id) ?? throw new InvalidOperationException("nothing exported");

        using var archive = new ZipArchive(new MemoryStream(zip));
        var docx = new MemoryStream();
        using (var entry = archive.Entries.Single(e => e.Name.EndsWith(".docx")).Open()) entry.CopyTo(docx);
        using var doc = WordprocessingDocument.Open(docx, false);
        var numbering = doc.MainDocumentPart!.NumberingDefinitionsPart!.Numbering;
        var instances = numbering.Elements<NumberingInstance>().ToList();

        bool Restarts(int numId, int level)
        {
            var num = instances.Single(n => n.NumberID!.Value == numId);
            var start = num.Elements<LevelOverride>().FirstOrDefault(o => o.LevelIndex!.Value == level)?.StartOverrideNumberingValue;
            if (start is not null) return start.Val!.Value == 1;
            var abstractId = num.AbstractNumId!.Val!.Value;
            return instances.First(n => n.AbstractNumId!.Val!.Value == abstractId).NumberID!.Value == numId;
        }

        return doc.MainDocumentPart.Document.Body!.Descendants<Paragraph>()
            .Select(p => (p, numPr: p.ParagraphProperties?.NumberingProperties))
            .Where(x => x.numPr?.NumberingId is not null)
            .Select(x =>
            {
                var numId = x.numPr!.NumberingId!.Val!.Value;
                var level = x.numPr.NumberingLevelReference?.Val?.Value ?? 0;
                return (x.p.InnerText, numId, level, Restarts(numId, level));
            })
            .ToList();
    }

    private static void AssertSeparateLists(List<(string Text, int NumId, int Level, bool Restarts)> items, params string[] firstItems)
    {
        var firsts = firstItems.Select(t => items.Single(i => i.Text == t)).ToList();
        Assert.Equal(firsts.Count, firsts.Select(f => f.NumId).Distinct().Count());
        Assert.All(firsts, f => Assert.True(f.Restarts, $"\"{f.Text}\" continues the numbering of an earlier list"));
    }

    [Fact]
    public async Task Two_numbered_lists_after_a_bulleted_list_each_start_at_one()
    {
        using var k = new Kit();

        var items = await ExportedListsAsync(k,
            "<ol><li data-list=\"bullet\">b1</li><li data-list=\"bullet\">b2</li></ol><p>between</p>" +
            "<ol><li data-list=\"ordered\">first-a</li><li data-list=\"ordered\">first-b</li></ol><p>between</p>" +
            "<ol><li data-list=\"ordered\">second-a</li><li data-list=\"ordered\">second-b</li></ol>");

        AssertSeparateLists(items, "first-a", "second-a");
        Assert.Equal(items.Single(i => i.Text == "first-a").NumId, items.Single(i => i.Text == "first-b").NumId);
    }

    [Fact]
    public async Task Two_numbered_lists_without_a_bulleted_list_each_start_at_one()
    {
        using var k = new Kit();

        var items = await ExportedListsAsync(k,
            "<ol><li data-list=\"ordered\">first-a</li><li data-list=\"ordered\">first-b</li></ol><p>between</p>" +
            "<ol><li data-list=\"ordered\">second-a</li></ol>");

        AssertSeparateLists(items, "first-a", "second-a");
    }

    [Fact]
    public async Task A_numbered_run_after_bullets_in_one_editor_list_starts_at_one()
    {
        using var k = new Kit();

        var items = await ExportedListsAsync(k,
            "<ol><li data-list=\"ordered\">n1</li><li data-list=\"ordered\">n2</li>" +
            "<li data-list=\"bullet\">b</li>" +
            "<li data-list=\"ordered\">m1</li><li data-list=\"ordered\">m2</li></ol>");

        AssertSeparateLists(items, "n1", "m1");
    }

    [Fact]
    public async Task A_numbered_sub_list_restarts_under_each_parent_item()
    {
        using var k = new Kit();

        var items = await ExportedListsAsync(k,
            "<ol><li data-list=\"ordered\">one</li>" +
            "<li data-list=\"ordered\" class=\"ql-indent-1\">one-a</li><li data-list=\"ordered\" class=\"ql-indent-1\">one-b</li>" +
            "<li data-list=\"ordered\">two</li>" +
            "<li data-list=\"ordered\" class=\"ql-indent-1\">two-a</li></ol>");

        // Word restarts a level by itself after any item of a higher level, so the sub-items sit one level
        // down in their parent's list; what matters is that the parent list itself doesn't continue.
        var one = items.Single(i => i.Text == "one");
        Assert.True(one.Restarts);
        Assert.All(new[] { "one-a", "one-b", "two-a" }, t => Assert.Equal(1, items.Single(i => i.Text == t).Level));
        Assert.Equal(one.NumId, items.Single(i => i.Text == "two").NumId);
    }
}
