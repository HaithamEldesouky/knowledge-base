using ITKnowledgeBase.Data;
using ITKnowledgeBase.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Tests;

/// <summary>
/// L07: a restore puts the uploads folder back to the backup's state — files uploaded
/// after the backup was taken are removed, files in the backup are kept.
/// </summary>
public class L07Tests : IDisposable
{
    private readonly string _dir;
    private readonly string _dbPath;
    private readonly string _uploads;

    public L07Tests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "kb-l07-test-" + Guid.NewGuid().ToString("N"));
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
    public async Task Restore_removes_uploads_added_after_the_backup()
    {
        using (var db = Context()) db.Database.EnsureCreated();
        SqliteConnection.ClearAllPools();
        var old = Path.Combine(_uploads, "old.png");
        await File.WriteAllTextAsync(old, "before");
        var svc = new BackupService(_dbPath, _uploads);
        var zip = await svc.CreateAsync();
        var added = Path.Combine(_uploads, "added-later.png");
        await File.WriteAllTextAsync(added, "after");

        await svc.RestoreAsync(new MemoryStream(zip));
        SqliteConnection.ClearAllPools();

        Assert.True(File.Exists(old));
        Assert.False(File.Exists(added));
    }

    [Fact]
    public async Task Restore_of_a_backup_without_uploads_empties_the_uploads_folder()
    {
        using (var db = Context()) db.Database.EnsureCreated();
        SqliteConnection.ClearAllPools();
        var svc = new BackupService(_dbPath, _uploads);
        var zip = await svc.CreateAsync();
        var added = Path.Combine(_uploads, "added-later.pdf");
        await File.WriteAllTextAsync(added, "after");

        await svc.RestoreAsync(new MemoryStream(zip));
        SqliteConnection.ClearAllPools();

        Assert.Empty(Directory.GetFiles(_uploads));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }
}
