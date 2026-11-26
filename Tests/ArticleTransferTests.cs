using System.IO.Compression;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

/// <summary>Export an article as a zip (Word file + media) and import it back: what goes out comes back, and a file
/// that can't be used is refused with something the person can act on.</summary>
public class ArticleTransferTests
{
    // A 1x1 PNG, for the thumbnail and inline pictures.
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private sealed class Kit : IDisposable
    {
        public TestDb Db { get; } = new(FakeUser.Admin("Root"));
        public FileStorageService Storage { get; } = new(new TempEnv(), NullLogger<FileStorageService>.Instance);
        public ArticleTransferService Transfer { get; }
        public Kit() { Transfer = new ArticleTransferService(Db.Db, Storage, new HtmlSanitizerService()); }
        public void Dispose() => Db.Dispose();

        /// <summary>Put bytes in the upload folder as if they had been uploaded; returns the /media URL.</summary>
        public string Upload(string extension, byte[] bytes)
        {
            var name = Guid.NewGuid().ToString("N") + extension;
            File.WriteAllBytes(Path.Combine(Storage.UploadRoot, name), bytes);
            return "/media/" + name;
        }

        public async Task AddUsersAsync()
        {
            Db.Db.Users.AddRange(
                new AppUser { Username = "alice", DisplayName = "Alice Smith", PasswordHash = "x" },
                new AppUser { Username = "bob", DisplayName = "Bob Jones", PasswordHash = "x" });
            await Db.Db.SaveChangesAsync();
        }

        public async Task<(byte[] Bytes, string FileName)> ExportAsync(string type, int id) =>
            await Transfer.ExportAsync(type, id) ?? throw new InvalidOperationException("nothing exported");

        public Task<ImportResult> ImportAsync(string type, byte[] bytes, string fileName) =>
            Transfer.ImportAsync(type, AsFormFile(bytes, fileName));
    }

    private static IFormFile AsFormFile(byte[] bytes, string fileName) =>
        new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", fileName);

    private static List<string> Entries(byte[] zip)
    {
        using var archive = new ZipArchive(new MemoryStream(zip));
        return archive.Entries.Select(e => e.FullName).ToList();
    }

    // ---- export

    [Fact]
    public async Task Export_makes_a_zip_with_the_word_file_and_the_media()
    {
        using var k = new Kit();
        var sol = new Solution { Title = "Fix VPN", Category = "Network", Summary = "s", ContentHtml = "<p>b</p>", ThumbnailUrl = k.Upload(".png", Png) };
        k.Db.Db.Solutions.Add(sol);
        await k.Db.Db.SaveChangesAsync();
        var file = k.Upload(".pdf", new byte[] { 1, 2, 3 });
        k.Db.Db.Attachments.Add(new Attachment { OwnerType = "Solution", OwnerId = sol.Id, FileName = "guide.pdf", Url = file });
        await k.Db.Db.SaveChangesAsync();

        var (bytes, name) = await k.ExportAsync("Solution", sol.Id);

        Assert.Equal("fix-vpn.zip", name);
        var entries = Entries(bytes);
        Assert.Contains("article.docx", entries);
        Assert.Contains("media/thumbnail.png", entries);
        Assert.Contains("media/attachments/guide.pdf", entries);
    }

    [Fact]
    public async Task Export_of_something_missing_gives_nothing()
    {
        using var k = new Kit();
        Assert.Null(await k.Transfer.ExportAsync("Solution", 999));
    }

    [Fact]
    public void Only_the_four_article_types_can_be_transferred()
    {
        Assert.True(ArticleTransferService.CanTransfer("Project"));
        Assert.True(ArticleTransferService.CanTransfer("TaskReport"));
        Assert.False(ArticleTransferService.CanTransfer("Request"));
        Assert.False(ArticleTransferService.CanTransfer("Nope"));
    }

    // ---- round trips

    [Fact]
    public async Task A_solution_comes_back_with_its_fields_and_formatted_body()
    {
        using var k = new Kit();
        var project = new Project { Name = "Portal" };
        k.Db.Db.Projects.Add(project);
        await k.Db.Db.SaveChangesAsync();
        var sol = new Solution
        {
            Title = "Fix VPN", Category = "Network", Summary = "Reset the profile", Tags = "vpn, network", ProjectId = project.Id,
            ContentHtml = "<p>Do <strong>this</strong> first:</p><ul><li>one</li><li>two</li></ul>",
        };
        k.Db.Db.Solutions.Add(sol);
        await k.Db.Db.SaveChangesAsync();

        var (zip, _) = await k.ExportAsync("Solution", sol.Id);
        var result = await k.ImportAsync("Solution", zip, "fix-vpn.zip");

        Assert.Equal("Fix VPN", result.Values["Title"]);
        Assert.Equal("Network", result.Values["Category"]);
        Assert.Equal("Reset the profile", result.Values["Summary"]);
        Assert.Equal("vpn, network", result.Values["Tags"]);
        Assert.Equal(project.Id.ToString(), result.Values["ProjectId"]);
        Assert.Contains("<strong>this</strong>", result.Values["ContentHtml"]);
        Assert.Contains("<li data-list=\"bullet\">one</li>", result.Values["ContentHtml"]);
        Assert.Empty(result.Notes);
    }

    [Fact]
    public async Task A_task_report_keeps_its_owner_by_login_and_N_A_stays_N_A()
    {
        using var k = new Kit();
        await k.AddUsersAsync();
        var owned = new TaskReport { Title = "Backups", Category = "Ops", Summary = "s", ContentHtml = "<p>b</p>", OwnerUsername = "alice" };
        var unowned = new TaskReport { Title = "Licences", Category = "Ops", Summary = "s", ContentHtml = "<p>b</p>", OwnerUsername = "N/A" };
        k.Db.Db.TaskReports.AddRange(owned, unowned);
        await k.Db.Db.SaveChangesAsync();

        var first = await k.ImportAsync("TaskReport", (await k.ExportAsync("TaskReport", owned.Id)).Bytes, "a.zip");
        var second = await k.ImportAsync("TaskReport", (await k.ExportAsync("TaskReport", unowned.Id)).Bytes, "b.zip");

        Assert.Equal("alice", first.Values["OwnerUsername"]);
        Assert.Equal("N/A", second.Values["OwnerUsername"]);
    }

    [Fact]
    public async Task A_script_keeps_its_code_line_for_line()
    {
        using var k = new Kit();
        var solution = new Solution { Title = "Reset", Category = "AD" };
        k.Db.Db.Solutions.Add(solution);
        await k.Db.Db.SaveChangesAsync();
        const string code = "param($Name)\nif ($Name) {\n    Get-ADUser $Name\n}\nWrite-Host \"a < b && c\"";
        var script = new Script { Title = "Get user", Language = "powershell", Description = "Looks up a user", Code = code, SolutionId = solution.Id };
        k.Db.Db.Scripts.Add(script);
        await k.Db.Db.SaveChangesAsync();

        var result = await k.ImportAsync("Script", (await k.ExportAsync("Script", script.Id)).Bytes, "s.zip");

        Assert.Equal(code, result.Values["Code"]);
        Assert.Equal("powershell", result.Values["Language"]);
        Assert.Equal("Looks up a user", result.Values["Description"]);
        Assert.Equal(solution.Id.ToString(), result.Values["SolutionId"]);
    }

    [Fact]
    public async Task Inline_code_keeps_its_code_style_and_a_code_block_keeps_its_lines()
    {
        using var k = new Kit();
        var sol = new Solution
        {
            Title = "DNS", Category = "Network", Summary = "s",
            ContentHtml = "<p>Run <code>ipconfig /flushdns</code> then retry.</p><pre><code>nslookup dc01\nping dc01</code></pre>",
        };
        k.Db.Db.Solutions.Add(sol);
        await k.Db.Db.SaveChangesAsync();
        var (zip, _) = await k.ExportAsync("Solution", sol.Id);

        // In Word: a run in the "Code" character style, which is Consolas.
        using (var doc = WordprocessingDocument.Open(new MemoryStream(DocxOf(zip)), false))
        {
            var main = doc.MainDocumentPart!;
            var run = main.Document!.Descendants<Run>().Single(r => r.InnerText == "ipconfig /flushdns");
            Assert.Equal("Code", run.RunProperties?.RunStyle?.Val?.Value);
            var style = main.StyleDefinitionsPart!.Styles!.Elements<Style>().Single(s => s.StyleId == "Code");
            Assert.Equal("Consolas", style.StyleRunProperties!.RunFonts!.Ascii?.Value);
        }

        var html = (await k.ImportAsync("Solution", zip, "dns.zip")).Values["ContentHtml"]!;

        Assert.Contains("<code>ipconfig /flushdns</code>", html);
        Assert.Matches(@"nslookup dc01<br\s*/?>\s*ping dc01", html);
    }

    private static byte[] DocxOf(byte[] zip)
    {
        using var archive = new ZipArchive(new MemoryStream(zip));
        using var docStream = new MemoryStream();
        using (var s = archive.GetEntry("article.docx")!.Open()) s.CopyTo(docStream);
        return docStream.ToArray();
    }

    [Fact]
    public async Task A_built_in_cover_picture_travels_in_the_document()
    {
        using var k = new Kit();
        var sol = new Solution { Title = "VPN", Category = "Network", Summary = "s", ContentHtml = "<p>b</p>", ThumbnailUrl = "/img/seed/network.jpg" };
        k.Db.Db.Solutions.Add(sol);
        await k.Db.Db.SaveChangesAsync();

        var (zip, _) = await k.ExportAsync("Solution", sol.Id);
        var result = await k.ImportAsync("Solution", zip, "vpn.zip");

        Assert.DoesNotContain(Entries(zip), e => e.StartsWith("media/thumbnail"));
        Assert.Equal("/img/seed/network.jpg", result.Values["ThumbnailUrl"]);
        Assert.Empty(result.Notes);
    }

    [Theory]
    [InlineData("https://evil.example/x.png")]
    [InlineData("/img/seed/../../App_Data/kb.db")]
    [InlineData("/media/abc.png")]
    public async Task A_cover_image_row_that_is_not_a_built_in_picture_is_noted_and_left_out(string edited)
    {
        using var k = new Kit();
        var report = new TaskReport { Title = "R", Category = "C", Summary = "s", ContentHtml = "<p>b</p>", OwnerUsername = "N/A", ThumbnailUrl = "/img/seed/network.jpg" };
        k.Db.Db.TaskReports.Add(report);
        await k.Db.Db.SaveChangesAsync();
        var docx = new MemoryStream();
        docx.Write(DocxOf((await k.ExportAsync("TaskReport", report.Id)).Bytes));
        using (var doc = WordprocessingDocument.Open(docx, true)) // someone edits the row in Word
            doc.MainDocumentPart!.Document!.Descendants<Text>().Single(t => t.Text == "/img/seed/network.jpg").Text = edited;

        var result = await k.ImportAsync("TaskReport", docx.ToArray(), "r.docx");

        Assert.False(result.Values.ContainsKey("ThumbnailUrl"));
        Assert.Contains(result.Notes, n => n.Contains("cover image"));
    }

    [Fact]
    public async Task A_project_comes_back_with_both_sections_and_its_uploaded_media()
    {
        using var k = new Kit();
        await k.AddUsersAsync();
        var project = new Project
        {
            Name = "SCVMM", Summary = "Hosts", OwnerUsername = "bob", Tags = "hyper-v",
            HowToUseHtml = "<p>Open the console.</p>", BuildDocsHtml = "<p>Built on SQL.</p>",
            ThumbnailUrl = k.Upload(".png", Png), VideoDurationSeconds = 95,
            VideoUrl = k.Upload(".mp4", new byte[] { 0, 0, 0, 24, 102, 116, 121, 112 }),
            VideoCaptionsUrl = k.Upload(".vtt", System.Text.Encoding.UTF8.GetBytes("WEBVTT\n\n00:00.000 --> 00:01.000\nHi")),
        };
        k.Db.Db.Projects.Add(project);
        await k.Db.Db.SaveChangesAsync();

        var result = await k.ImportAsync("Project", (await k.ExportAsync("Project", project.Id)).Bytes, "p.zip");

        Assert.Equal("SCVMM", result.Values["Name"]);
        Assert.Equal("bob", result.Values["OwnerUsername"]);
        Assert.Equal("95", result.Values["VideoDurationSeconds"]);
        Assert.Contains("Open the console.", result.Values["HowToUseHtml"]);
        Assert.Contains("Built on SQL.", result.Values["BuildDocsHtml"]);
        foreach (var field in new[] { "ThumbnailUrl", "VideoUrl", "VideoCaptionsUrl" })
        {
            Assert.StartsWith("/media/", result.Values[field]);
            Assert.True(File.Exists(k.Storage.LocalPath(result.Values[field]!)), field);
            Assert.NotEqual(project.GetType().GetProperty(field)!.GetValue(project), result.Values[field]); // a copy, not the original
        }
    }

    [Fact]
    public async Task An_external_featured_video_link_travels_in_the_document()
    {
        using var k = new Kit();
        var project = new Project { Name = "P", Summary = "s", HowToUseHtml = "<p>x</p>", VideoUrl = "https://example.sharepoint.com/v/abc" };
        k.Db.Db.Projects.Add(project);
        await k.Db.Db.SaveChangesAsync();

        var result = await k.ImportAsync("Project", (await k.ExportAsync("Project", project.Id)).Bytes, "p.zip");

        Assert.Equal("https://example.sharepoint.com/v/abc", result.Values["VideoUrl"]);
    }

    [Fact]
    public async Task A_picture_in_the_body_is_embedded_and_comes_back_as_a_new_upload()
    {
        using var k = new Kit();
        var picture = k.Upload(".png", Png);
        var sol = new Solution { Title = "With picture", Category = "C", Summary = "s", ContentHtml = $"<p>See below</p><p><img src=\"{picture}\"></p>" };
        k.Db.Db.Solutions.Add(sol);
        await k.Db.Db.SaveChangesAsync();

        var result = await k.ImportAsync("Solution", (await k.ExportAsync("Solution", sol.Id)).Bytes, "x.zip");

        var html = result.Values["ContentHtml"]!;
        var src = System.Text.RegularExpressions.Regex.Match(html, "<img[^>]*src=\"(/media/[^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(src);
        Assert.NotEqual(picture, src);
        Assert.True(File.Exists(k.Storage.LocalPath(src)));
    }

    [Fact]
    public async Task An_uploaded_video_in_the_body_becomes_a_note_and_its_file_goes_in_the_zip()
    {
        using var k = new Kit();
        var video = k.Upload(".mp4", new byte[] { 1, 2, 3, 4 });
        var sol = new Solution { Title = "With video", Category = "C", Summary = "s", ContentHtml = $"<p>Watch</p><video controls src=\"{video}\"></video>" };
        k.Db.Db.Solutions.Add(sol);
        await k.Db.Db.SaveChangesAsync();

        var (zip, _) = await k.ExportAsync("Solution", sol.Id);

        Assert.Contains($"media/inline/{Path.GetFileName(video)}", Entries(zip));
        var result = await k.ImportAsync("Solution", zip, "x.zip");
        Assert.Contains("[Video:", result.Values["ContentHtml"]);
    }

    [Fact]
    public async Task The_word_file_is_well_formed_so_Word_will_open_it()
    {
        using var k = new Kit();
        var picture = k.Upload(".png", Png);
        var sol = new Solution
        {
            Title = "Everything", Category = "C", Summary = "line one\nline two",
            ContentHtml = $"<h2>Head</h2><p>Text <b>bold</b> <i>it</i> <code>code</code> <a href=\"https://example.com\">link</a></p><pre>a\nb</pre><ol><li>a</li></ol><table><tr><td>x</td><td>y</td></tr></table><p><img src=\"{picture}\"></p>",
        };
        k.Db.Db.Solutions.Add(sol);
        await k.Db.Db.SaveChangesAsync();
        var (zip, _) = await k.ExportAsync("Solution", sol.Id);

        using var archive = new ZipArchive(new MemoryStream(zip));
        using var docStream = new MemoryStream();
        using (var s = archive.GetEntry("article.docx")!.Open()) s.CopyTo(docStream);
        using var doc = WordprocessingDocument.Open(docStream, false);
        // Office 2010 rules: the converter writes w:start / w:end indents, which Word 2010 and later read.
        var errors = new DocumentFormat.OpenXml.Validation.OpenXmlValidator(FileFormatVersions.Office2010).Validate(doc).Select(e => e.Description).ToList();

        Assert.True(errors.Count == 0, string.Join(" | ", errors));
    }

    // ---- what is reported rather than carried

    [Fact]
    public async Task An_owner_or_related_item_that_does_not_exist_here_is_noted_and_left_blank()
    {
        using var k = new Kit();
        await k.AddUsersAsync();
        var report = new TaskReport { Title = "R", Category = "C", Summary = "s", ContentHtml = "<p>b</p>", OwnerUsername = "alice" };
        k.Db.Db.TaskReports.Add(report);
        await k.Db.Db.SaveChangesAsync();
        var (zip, _) = await k.ExportAsync("TaskReport", report.Id);

        // Somewhere else: nobody called alice, and no project.
        k.Db.Db.Users.RemoveRange(k.Db.Db.Users.ToList());
        await k.Db.Db.SaveChangesAsync();
        var result = await k.ImportAsync("TaskReport", zip, "r.zip");

        Assert.False(result.Values.ContainsKey("OwnerUsername"));
        Assert.Contains(result.Notes, n => n.Contains("Alice Smith") && n.Contains("not a user"));
    }

    [Fact]
    public async Task Attachments_in_the_zip_are_counted_but_not_imported()
    {
        using var k = new Kit();
        var sol = new Solution { Title = "A", Category = "C", Summary = "s", ContentHtml = "<p>b</p>" };
        k.Db.Db.Solutions.Add(sol);
        await k.Db.Db.SaveChangesAsync();
        k.Db.Db.Attachments.AddRange(
            new Attachment { OwnerType = "Solution", OwnerId = sol.Id, FileName = "a.pdf", Url = k.Upload(".pdf", new byte[] { 1 }) },
            new Attachment { OwnerType = "Solution", OwnerId = sol.Id, FileName = "a.pdf", Url = k.Upload(".pdf", new byte[] { 2 }) });
        await k.Db.Db.SaveChangesAsync();
        var (zip, _) = await k.ExportAsync("Solution", sol.Id);

        Assert.Equal(2, Entries(zip).Count(e => e.StartsWith("media/attachments/")));
        var result = await k.ImportAsync("Solution", zip, "x.zip");

        Assert.Contains(result.Notes, n => n.StartsWith("2 attachment files"));
    }

    // ---- files that can't be used

    [Fact]
    public async Task A_file_of_another_type_is_refused_with_where_to_import_it()
    {
        using var k = new Kit();
        var script = new Script { Title = "S", Language = "bash", Description = "d", Code = "ls" };
        k.Db.Db.Scripts.Add(script);
        await k.Db.Db.SaveChangesAsync();
        var (zip, _) = await k.ExportAsync("Script", script.Id);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => k.ImportAsync("Solution", zip, "s.zip"));

        Assert.Contains("script", ex.Message);
        Assert.Contains("solution", ex.Message);
    }

    [Theory]
    [InlineData("old.doc", "Save As")]
    [InlineData("notes.txt", ".docx")]
    [InlineData("data.pdf", ".zip")]
    public async Task Other_file_types_are_refused_with_what_to_do(string fileName, string hint)
    {
        using var k = new Kit();
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => k.ImportAsync("Solution", new byte[] { 1, 2, 3 }, fileName));
        Assert.Contains(hint, ex.Message);
    }

    [Fact]
    public async Task No_file_chosen_is_refused()
    {
        using var k = new Kit();
        await Assert.ThrowsAsync<InvalidOperationException>(() => k.Transfer.ImportAsync("Solution", null));
    }

    [Fact]
    public async Task A_zip_without_the_word_file_is_refused()
    {
        using var k = new Kit();
        var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
            using (var w = new StreamWriter(zip.CreateEntry("readme.txt").Open())) w.Write("hi");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => k.ImportAsync("Solution", buffer.ToArray(), "x.zip"));
        Assert.Contains("article.docx", ex.Message);
    }

    [Fact]
    public async Task A_broken_zip_is_refused()
    {
        using var k = new Kit();
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => k.ImportAsync("Solution", new byte[] { 1, 2, 3, 4, 5 }, "x.zip"));
        Assert.Contains("zip", ex.Message);
    }

    [Fact]
    public async Task A_thumbnail_that_is_not_a_picture_is_left_out_and_nothing_is_stored_from_it()
    {
        using var k = new Kit();
        var sol = new Solution { Title = "A", Category = "C", Summary = "s", ContentHtml = "<p>b</p>" };
        k.Db.Db.Solutions.Add(sol);
        await k.Db.Db.SaveChangesAsync();
        var (zip, _) = await k.ExportAsync("Solution", sol.Id);
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        var doc = archive.GetEntry("article.docx")!;
        var docBytes = new MemoryStream();
        using (var s = doc.Open()) s.CopyTo(docBytes);

        var tampered = new MemoryStream();
        using (var z = new ZipArchive(tampered, ZipArchiveMode.Create, true))
        {
            using (var s = z.CreateEntry("article.docx").Open()) s.Write(docBytes.ToArray());
            using (var s = z.CreateEntry("media/thumbnail.mp4").Open()) s.Write(new byte[] { 1, 2, 3 });
            using (var s = z.CreateEntry("../thumbnail.png").Open()) s.Write(Png); // outside media/: ignored
        }
        var before = Directory.GetFiles(k.Storage.UploadRoot).Length;

        var result = await k.ImportAsync("Solution", tampered.ToArray(), "x.zip");

        Assert.False(result.Values.ContainsKey("ThumbnailUrl"));
        Assert.Contains(result.Notes, n => n.Contains("not a image") || n.Contains("not a"));
        Assert.Equal(before, Directory.GetFiles(k.Storage.UploadRoot).Length);
    }

    // ---- a Word file that did not come from an export

    private static byte[] PlainDocx(params (string? style, string text)[] paragraphs)
    {
        var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            var styles = main.AddNewPart<StyleDefinitionsPart>();
            styles.Styles = new Styles(new Style(new StyleName { Val = "heading 1" }) { Type = StyleValues.Paragraph, StyleId = "Heading1" });
            main.Document = new Document(new Body(paragraphs.Select(p =>
                new Paragraph(p.style is null ? null : new ParagraphProperties(new ParagraphStyleId { Val = p.style }), new Run(new Text(p.text))))));
            main.Document.Save();
        }
        return ms.ToArray();
    }

    [Fact]
    public async Task Any_word_file_can_start_an_article_its_first_heading_is_the_title()
    {
        using var k = new Kit();
        var docx = PlainDocx(("Heading1", "Printer queue stuck"), (null, "Restart the spooler."), (null, "Then retry."));

        var result = await k.ImportAsync("Solution", docx, "notes.docx");

        Assert.Equal("Printer queue stuck", result.Values["Title"]);
        Assert.Contains("Restart the spooler.", result.Values["ContentHtml"]);
        Assert.DoesNotContain("Printer queue stuck", result.Values["ContentHtml"]);
    }

    [Fact]
    public async Task A_plain_word_file_for_a_script_becomes_its_code()
    {
        using var k = new Kit();
        var docx = PlainDocx(("Heading1", "Clean temp"), (null, "Remove-Item $env:TEMP\\* -Recurse"));

        var result = await k.ImportAsync("Script", docx, "s.docx");

        Assert.Equal("Clean temp", result.Values["Title"]);
        Assert.Equal("Remove-Item $env:TEMP\\* -Recurse", result.Values["Code"]);
    }

    [Fact]
    public async Task Imported_html_is_sanitised()
    {
        using var k = new Kit();
        var docx = PlainDocx(("Heading1", "T"), (null, "<script>alert(1)</script>safe text"));

        var result = await k.ImportAsync("Solution", docx, "x.docx");

        Assert.DoesNotContain("<script", result.Values["ContentHtml"]);
        Assert.Contains("safe text", result.Values["ContentHtml"]);
    }

    // ---- filling the form

    [Fact]
    public void Apply_fills_only_what_the_file_carried()
    {
        var solution = new Solution { Title = "keep me?", Summary = "keep" };
        var result = new ImportResult(new Dictionary<string, string?>
        {
            ["Title"] = "New title", ["Category"] = "Net", ["ProjectId"] = "7", ["NotAProperty"] = "x", ["ProjectId2"] = "y",
        }, new List<string>());

        ArticleTransferService.Apply(solution, result);

        Assert.Equal("New title", solution.Title);
        Assert.Equal("Net", solution.Category);
        Assert.Equal(7, solution.ProjectId);
        Assert.Equal("keep", solution.Summary);
    }

    [Fact]
    public void Storage_save_refuses_disallowed_types_and_empty_files()
    {
        var storage = new FileStorageService(new TempEnv(), NullLogger<FileStorageService>.Instance);
        Assert.Throws<InvalidOperationException>(() => storage.Save(new MemoryStream(new byte[] { 1 }), "run.exe"));
        Assert.Throws<InvalidOperationException>(() => storage.Save(new MemoryStream(), "empty.png"));
        var (url, kind) = storage.Save(new MemoryStream(Png), "pic.PNG");
        Assert.Equal("image", kind);
        Assert.True(File.Exists(storage.LocalPath(url)));
    }

    // ---- the Create pages

    private static (ITKnowledgeBase.Pages.TaskReports.CreateModel page, FakeUser user) CreatePage(Kit k)
    {
        var user = FakeUser.Editor("Alice");
        var services = new TestServices(k.Db.Db, user);
        var page = new ITKnowledgeBase.Pages.TaskReports.CreateModel(k.Db.Db, user, new HtmlSanitizerService(), services.Content, k.Transfer);
        page.PageContext = new Microsoft.AspNetCore.Mvc.RazorPages.PageContext { ViewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary()) }; // what the page loads its dropdowns into
        return (page, user);
    }

    [Fact]
    public async Task The_create_page_fills_its_form_from_the_file_and_saves_nothing()
    {
        using var k = new Kit();
        await k.AddUsersAsync();
        var source = new TaskReport { Title = "Backups", Category = "Ops", Summary = "Weekly", ContentHtml = "<p>Check them.</p>", OwnerUsername = "bob" };
        k.Db.Db.TaskReports.Add(source);
        await k.Db.Db.SaveChangesAsync();
        var (zip, _) = await k.ExportAsync("TaskReport", source.Id);
        var (page, _) = CreatePage(k);

        var result = await page.OnPostImportAsync(AsFormFile(zip, "backups.zip"));

        Assert.IsType<Microsoft.AspNetCore.Mvc.RazorPages.PageResult>(result);
        Assert.Equal("Backups", page.TaskReport.Title);
        Assert.Equal("bob", page.TaskReport.OwnerUsername);
        Assert.Contains("Check them.", page.TaskReport.ContentHtml);
        Assert.True(page.ModelState.IsValid);
        Assert.Equal(1, await k.Db.Db.TaskReports.CountAsync()); // only the source exists
    }

    [Fact]
    public async Task The_create_page_owner_defaults_to_the_creator_when_the_file_names_none()
    {
        using var k = new Kit();
        var docx = PlainDocx(("Heading1", "Notes"), (null, "Body text."));
        var (page, user) = CreatePage(k);

        await page.OnPostImportAsync(AsFormFile(docx, "notes.docx"));

        Assert.Equal(user.Username, page.TaskReport.OwnerUsername);
        Assert.Equal("Notes", page.TaskReport.Title);
    }

    [Fact]
    public async Task The_create_page_shows_why_a_file_was_refused()
    {
        using var k = new Kit();
        var (page, _) = CreatePage(k);

        await page.OnPostImportAsync(AsFormFile(new byte[] { 1, 2, 3 }, "old.doc"));

        Assert.False(page.ModelState.IsValid);
        Assert.Contains("Save As", page.ModelState[string.Empty]!.Errors[0].ErrorMessage);
    }

    [Fact]
    public async Task Create_keeps_a_carried_thumbnail_only_if_it_is_our_upload_or_a_built_in_picture()
    {
        var user = FakeUser.Admin("Root");
        using var t = new TestDb(user);
        var content = new TestServices(t.Db, user).Content;
        var item = new Solution { Title = "T", Category = "C", Summary = "s", ContentHtml = "<p>b</p>", ThumbnailUrl = "https://evil.example/x.png" };
        var carried = new Solution { Title = "T2", Category = "C", Summary = "s", ContentHtml = "<p>b</p>", ThumbnailUrl = "/media/abc.png" };
        var builtIn = new Solution { Title = "T3", Category = "C", Summary = "s", ContentHtml = "<p>b</p>", ThumbnailUrl = "/img/seed/network.jpg" };
        var climbing = new Solution { Title = "T4", Category = "C", Summary = "s", ContentHtml = "<p>b</p>", ThumbnailUrl = "/img/seed/../x.png" };

        foreach (var s in new[] { item, carried, builtIn, climbing }) await content.CreateAsync("Solution", s, null);

        Assert.Null(item.ThumbnailUrl);
        Assert.Equal("/media/abc.png", carried.ThumbnailUrl);
        Assert.Equal("/img/seed/network.jpg", builtIn.ThumbnailUrl);
        Assert.Null(climbing.ThumbnailUrl);
    }
}
