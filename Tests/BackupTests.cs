using ITKnowledgeBase.Data;
using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Tests;

/// <summary>
/// Proves the backup zip round-trips: content rows and uploaded files survive a
/// backup → wipe → restore cycle against a real on-disk SQLite database — and that only an
/// admin may take one or restore one, since either hands over or replaces the whole KB.
/// </summary>
public class BackupTests : IDisposable
{
    private readonly string _dir;
    private readonly string _dbPath;
    private readonly string _uploads;

    public BackupTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "kb-backup-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _dbPath = Path.Combine(_dir, "kb.db");
        _uploads = Path.Combine(_dir, "uploads");
        Directory.CreateDirectory(_uploads);
    }

    private AppDbContext Context()
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_dbPath}")
            .ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning))
            .Options;
        return new AppDbContext(opts, FakeUser.Admin("tester"));
    }

    [Fact]
    public async Task Backup_then_restore_brings_back_content_and_files()
    {
        // Arrange: seed a database and an uploaded file.
        using (var db = Context())
        {
            db.Database.EnsureCreated();
            db.Solutions.Add(new Solution { Title = "KeepMe", Category = "Ops", IsPublished = true });
            db.Scripts.Add(new Script { Title = "Rotate", Language = "PowerShell", Code = "echo hi", IsPublished = true });
            db.SaveChanges();
        }
        var filePath = Path.Combine(_uploads, "runbook.txt");
        await File.WriteAllTextAsync(filePath, "important contents");
        SqliteConnection.ClearAllPools(); // release the file handle before snapshotting

        var svc = new BackupService(_dbPath, _uploads);

        // Act 1: take a backup.
        var zip = await svc.CreateAsync();
        Assert.NotEmpty(zip);

        // Act 2: simulate data loss — wipe rows and delete the upload.
        using (var db = Context())
        {
            db.Solutions.RemoveRange(db.Solutions);
            db.Scripts.RemoveRange(db.Scripts);
            db.SaveChanges();
        }
        File.Delete(filePath);
        SqliteConnection.ClearAllPools();

        using (var db = Context())
            Assert.Empty(db.Solutions); // confirm the loss
        SqliteConnection.ClearAllPools();

        // Act 3: restore from the backup.
        await svc.RestoreAsync(new MemoryStream(zip));
        SqliteConnection.ClearAllPools();

        // Assert: content and file are back exactly as they were.
        using (var db = Context())
        {
            Assert.Equal(new[] { "KeepMe" }, db.Solutions.Select(s => s.Title).ToArray());
            Assert.Equal(new[] { "Rotate" }, db.Scripts.Select(s => s.Title).ToArray());
        }
        Assert.True(File.Exists(filePath));
        Assert.Equal("important contents", await File.ReadAllTextAsync(filePath));
    }

    [Fact]
    public async Task Restore_rejects_a_zip_with_no_database()
    {
        using (var db = Context()) db.Database.EnsureCreated();
        SqliteConnection.ClearAllPools();

        // A zip that contains only an uploads file, no kb.db.
        using var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            var e = zip.CreateEntry("uploads/x.txt");
            await using var w = new StreamWriter(e.Open());
            await w.WriteAsync("nope");
        }
        ms.Position = 0;

        var svc = new BackupService(_dbPath, _uploads);
        await Assert.ThrowsAsync<InvalidDataException>(() => svc.RestoreAsync(ms));
    }

    /// <summary>A Write + Delete user who is not an admin — the account the old gates let through.</summary>
    private static FakeUser Editor() => FakeUser.Editor("Eve");

    /// <summary>A POST carrying <paramref name="zip"/> in the "file" field, as the Settings card sends it.</summary>
    private static HttpRequest RestoreRequest(byte[]? zip)
    {
        var http = new DefaultHttpContext();
        http.Request.ContentType = "multipart/form-data; boundary=x";
        var files = new FormFileCollection();
        if (zip is not null)
            files.Add(new FormFile(new MemoryStream(zip), 0, zip.Length, "file", "kb-backup.zip")
            {
                Headers = new HeaderDictionary(), ContentType = "application/zip"
            });
        http.Request.Form = new FormCollection(null, files);
        return http.Request;
    }

    private static int? StatusOf(IResult result) => (result as IStatusCodeHttpResult)?.StatusCode;

    [Fact]
    public async Task Backup_download_is_refused_to_a_non_admin_editor()
    {
        using (var db = Context()) db.Database.EnsureCreated();
        SqliteConnection.ClearAllPools();

        var result = await ApiEndpoints.DownloadBackupAsync(Editor(), new BackupService(_dbPath, _uploads), default);

        Assert.Equal(403, StatusOf(result));
    }

    [Fact]
    public async Task Backup_download_is_a_zip_for_an_admin()
    {
        using (var db = Context()) db.Database.EnsureCreated();
        SqliteConnection.ClearAllPools();

        var result = await ApiEndpoints.DownloadBackupAsync(FakeUser.Admin("Ada"), new BackupService(_dbPath, _uploads), default);

        var file = Assert.IsType<FileContentHttpResult>(result);
        Assert.Equal("application/zip", file.ContentType);
        Assert.NotEmpty(file.FileContents.ToArray());
    }

    [Fact]
    public async Task Restore_is_refused_to_a_non_admin_editor_and_leaves_the_data_alone()
    {
        using (var db = Context())
        {
            db.Database.EnsureCreated();
            db.Solutions.Add(new Solution { Title = "Original", Category = "Ops", IsPublished = true });
            db.SaveChanges();
        }
        SqliteConnection.ClearAllPools();
        var svc = new BackupService(_dbPath, _uploads);
        var zip = await svc.CreateAsync();
        using (var db = Context())
        {
            db.Solutions.Single().Title = "Edited since";
            db.SaveChanges();
        }
        SqliteConnection.ClearAllPools();

        var result = await ApiEndpoints.RestoreBackupAsync(RestoreRequest(zip), Editor(), svc, null!, default);

        Assert.Equal(403, StatusOf(result));
        using (var db = Context())
            Assert.Equal("Edited since", db.Solutions.Single().Title);
    }

    [Fact]
    public async Task Restore_lets_an_admin_through_the_gate()
    {
        var svc = new BackupService(_dbPath, _uploads);

        // No file: an admin passes the gate and gets the "no file" answer, not 403.
        var result = await ApiEndpoints.RestoreBackupAsync(RestoreRequest(null), FakeUser.Admin("Ada"), svc, null!, default);

        Assert.Equal(400, StatusOf(result));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }
}
