using System.IO.Compression;
using System.Text.Json;
using ITKnowledgeBase.Data;
using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

/// <summary>The app's half of Account &amp; settings → Update: staging and checking a package,
/// the backup and request handed to the server helper, rollback, cancel, and the report.</summary>
public class UpdateServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kb-update-test-" + Guid.NewGuid().ToString("N"));
    private readonly TestDb _t = new(FakeUser.Admin("Root"));
    private readonly RecordingEmail _email;
    private string UpdDir => Path.Combine(_root, "App_Data", "update");

    public UpdateServiceTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "App_Data", "uploads"));
        using (var c = new SqliteConnection($"Data Source={Path.Combine(_root, "App_Data", "kb.db")}"))
        {
            c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "CREATE TABLE t(x)"; cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();
        _email = new RecordingEmail(_t.Db);
    }

    public void Dispose()
    {
        _t.Dispose(); SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, true); } catch { }
    }

    private sealed class RecordingEmail : EmailService
    {
        public List<(string Subject, string To)> Sent { get; } = new();
        public RecordingEmail(AppDbContext db) : base(db, new HttpContextAccessor(), NullLogger<EmailService>.Instance) { }
        public override Task<(bool ok, string? error)> SendAsync(string subject, string htmlBody, string? recipientsOverride = null)
        {
            Sent.Add((subject, recipientsOverride ?? "")); return Task.FromResult<(bool, string?)>((true, null));
        }
    }

    private UpdateService Service(string installed = "2.8") => new(_root, installed,
        new BackupService(Path.Combine(_root, "App_Data", "kb.db"), Path.Combine(_root, "App_Data", "uploads")),
        new ActivityService(_t.Db, FakeUser.Admin("Root"), NullLogger<ActivityService>.Instance), _email, _t.Db);

    /// <summary>A zip shaped like build-package.ps1's output.</summary>
    public static byte[] Package(string version, string product = "ITKnowledgeBase", bool withDll = true)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string text) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write(text); }
            // Windows PowerShell writes the manifest with a BOM; the reader must cope.
            Add("package.manifest.json", "﻿" + JsonSerializer.Serialize(new { product, version, runtime = "win-x64" }));
            Add("web.config", "<configuration />");
            if (withDll) Add("ITKnowledgeBase.dll", "MZ");
            Add("deploy\\update.ps1", "# script");
        }
        return ms.ToArray();
    }

    private static Func<Stream, Task> From(byte[] bytes) => s => s.WriteAsync(bytes).AsTask();
    private void HelperAlive(TimeSpan? age = null) { Directory.CreateDirectory(UpdDir); File.WriteAllText(Path.Combine(UpdDir, "helper.json"),
        JsonSerializer.Serialize(new { lastRun = DateTime.UtcNow - (age ?? TimeSpan.Zero) })); }
    private void WriteStatus(object status) { Directory.CreateDirectory(UpdDir); File.WriteAllText(Path.Combine(UpdDir, "status.json"), "﻿" + JsonSerializer.Serialize(status)); }

    [Theory]
    [InlineData("2.9", "update")]
    [InlineData("2.10", "update")]
    [InlineData("2.8", "reinstall")]
    [InlineData("2.7", "downgrade")]
    public async Task Stage_keeps_a_package_and_says_how_it_compares(string version, string kind)
    {
        var svc = Service();

        var staged = await svc.StageAsync(From(Package(version)), "Upload", "Root");

        Assert.Equal(version, staged.Version);
        Assert.Equal(kind, svc.KindOf(staged.Version));
        Assert.True(File.Exists(Path.Combine(UpdDir, "packages", $"ITKnowledgeBase-{version}-win-x64.zip")));
        Assert.Equal(version, svc.GetState().Staged!.Version);
    }

    [Fact]
    public async Task Stage_refuses_what_is_not_our_package_and_keeps_nothing()
    {
        var svc = Service();

        var notZip = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.StageAsync(From("hello"u8.ToArray()), "Upload", "Root"));
        var other = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.StageAsync(From(Package("2.9", product: "Other")), "Upload", "Root"));
        var noDll = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.StageAsync(From(Package("2.9", withDll: false)), "Upload", "Root"));

        Assert.Contains("not a readable zip", notZip.Message);
        Assert.Contains("manifest", other.Message);
        Assert.Contains("not an IT Knowledge Base package", noDll.Message);
        Assert.Empty(Directory.GetFiles(Path.Combine(UpdDir, "packages")));
        Assert.Null(svc.GetState().Staged);
    }

    [Fact]
    public async Task A_new_package_replaces_the_staged_one()
    {
        var svc = Service();

        await svc.StageAsync(From(Package("2.9")), "Upload", "Root");
        await svc.StageAsync(From(Package("3.0")), "GitHub", "Root");

        Assert.Equal(new[] { "ITKnowledgeBase-3.0-win-x64.zip" }, Directory.GetFiles(Path.Combine(UpdDir, "packages")).Select(Path.GetFileName));
        Assert.Equal("GitHub", svc.GetState().Staged!.Source);
    }

    [Fact]
    public async Task Start_refuses_when_the_server_helper_is_not_running()
    {
        var svc = Service();
        await svc.StageAsync(From(Package("2.9")), "Upload", "Root");
        HelperAlive(TimeSpan.FromMinutes(10));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.StartAsync("Root"));

        Assert.Contains("update helper is not running", ex.Message);
        Assert.False(svc.GetState().HelperReady);
        Assert.Null(svc.GetState().Pending);
    }

    [Theory]
    [InlineData("2.9", false, false)]
    [InlineData("2.8", true, false)]
    [InlineData("2.7", false, true)]
    public async Task Start_backs_up_first_then_queues_the_request(string version, bool reinstall, bool force)
    {
        var svc = Service();
        await svc.StageAsync(From(Package(version)), "Upload", "Root");
        HelperAlive();

        var req = await svc.StartAsync("Root");

        Assert.Equal(("update", "2.8", version, reinstall, force), (req.Action, req.FromVersion, req.ToVersion, req.Reinstall, req.Force));
        Assert.Equal($"packages/ITKnowledgeBase-{version}-win-x64.zip", req.Package);
        var backup = Path.Combine(UpdDir, req.Backup.Replace('/', Path.DirectorySeparatorChar));
        using (var zip = ZipFile.OpenRead(backup)) Assert.Contains(zip.Entries, e => e.FullName == "kb.db");
        Assert.Equal(req.Id, svc.GetState().Pending!.Id);
        Assert.Null(svc.GetState().Staged);
        Assert.Contains(await _t.Db.ActivityLogs.ToListAsync(), a => a.Action == "Update requested" && a.Title == $"Version 2.8 → {version}");
    }

    [Fact]
    public async Task Nothing_new_starts_while_an_update_is_pending_or_running()
    {
        var svc = Service();
        await svc.StageAsync(From(Package("2.9")), "Upload", "Root");
        HelperAlive();
        await svc.StartAsync("Root");

        var pending = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.StageAsync(From(Package("3.0")), "Upload", "Root"));
        File.Delete(Path.Combine(UpdDir, "request.json"));
        WriteStatus(new { id = "x", action = "update", state = "running", fromVersion = "2.8", toVersion = "2.9", requestedBy = "Root" });
        var running = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.StageAsync(From(Package("3.0")), "Upload", "Root"));

        Assert.Contains("already in progress", pending.Message);
        Assert.Contains("already in progress", running.Message);
    }

    [Fact]
    public async Task Cancel_withdraws_a_request_only_until_the_helper_picks_it_up()
    {
        var svc = Service();
        await svc.StageAsync(From(Package("2.9")), "Upload", "Root");
        HelperAlive();
        var req = await svc.StartAsync("Root");

        Assert.True(svc.Cancel());
        Assert.Null(svc.GetState().Pending);

        await svc.StageAsync(From(Package("2.9")), "Upload", "Root");
        req = await svc.StartAsync("Root");
        WriteStatus(new { id = req.Id, action = "update", state = "running", fromVersion = "2.8", toVersion = "2.9", requestedBy = "Root" });
        Assert.False(svc.Cancel());
    }

    [Fact]
    public async Task Rollback_needs_a_previous_version_and_backs_up_today_first()
    {
        var svc = Service("2.9");
        HelperAlive();
        var none = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.RollbackAsync("Root"));
        WriteStatus(new
        {
            id = "a", action = "update", state = "succeeded", fromVersion = "2.8", toVersion = "2.9", requestedBy = "Root",
            finishedAt = DateTime.UtcNow, previous = new { version = "2.8", backup = "backups/pre-update.zip", at = DateTime.UtcNow },
        });

        var req = await svc.RollbackAsync("Root");

        Assert.Contains("no previous version", none.Message);
        Assert.Equal(("rollback", "2.9", "2.8"), (req.Action, req.FromVersion, req.ToVersion));
        Assert.StartsWith("backups/pre-rollback-2.9-to-2.8-", req.Backup);
        Assert.True(File.Exists(Path.Combine(UpdDir, req.Backup.Replace('/', Path.DirectorySeparatorChar))));
    }

    [Fact]
    public async Task Old_backups_are_pruned_but_the_one_a_rollback_needs_is_kept()
    {
        var svc = Service();
        HelperAlive();
        var dir = Path.Combine(UpdDir, "backups");
        Directory.CreateDirectory(dir);
        for (var i = 0; i < 5; i++)
        {
            var f = Path.Combine(dir, $"old-{i}.zip"); File.WriteAllText(f, "x");
            File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-10 + i));
        }
        WriteStatus(new
        {
            id = "a", action = "update", state = "succeeded", fromVersion = "2.7", toVersion = "2.8", requestedBy = "Root",
            finishedAt = DateTime.UtcNow, previous = new { version = "2.7", backup = "backups/old-0.zip", at = DateTime.UtcNow },
        });
        await svc.StageAsync(From(Package("2.9")), "Upload", "Root");

        await svc.StartAsync("Root");

        var left = Directory.GetFiles(dir).Select(Path.GetFileName).ToList();
        Assert.Equal(UpdateService.BackupsKept + 1, left.Count);
        Assert.Contains("old-0.zip", left);
        Assert.Contains("old-4.zip", left);
        Assert.DoesNotContain("old-1.zip", left);
    }

    [Theory]
    [InlineData("update", "succeeded", "Updated", "IT Knowledge Base updated to 2.9")]
    [InlineData("update", "rolled-back", "Update rolled back", "IT Knowledge Base update to 2.9 failed and was rolled back")]
    [InlineData("update", "failed", "Update failed", "IT Knowledge Base update to 2.9 failed")]
    [InlineData("rollback", "rolled-back", "Rolled back", "IT Knowledge Base rolled back to 2.9")]
    public async Task A_finished_update_is_reported_once_to_the_log_and_the_admins(string action, string state, string logged, string subject)
    {
        _t.Db.Users.Add(new AppUser { Username = "boss", DisplayName = "Boss", PasswordHash = "x", Role = "Admin", Email = "boss@example.com" });
        _t.Db.Users.Add(new AppUser { Username = "ed", DisplayName = "Ed", PasswordHash = "x", Role = "Editor", Email = "ed@example.com" });
        await _t.Db.SaveChangesAsync();
        var svc = Service();
        WriteStatus(new { id = "r1", action, state, fromVersion = "2.8", toVersion = "2.9", message = "why", requestedBy = "Root", finishedAt = DateTime.UtcNow });

        var first = await svc.ReportAsync();
        var second = await svc.ReportAsync();

        Assert.True(first);
        Assert.False(second);
        var log = Assert.Single(await _t.Db.ActivityLogs.ToListAsync());
        Assert.Equal((logged, "System", "Root", "why"), (log.Action, log.EntityType, log.UserName, log.Details));
        var mail = Assert.Single(_email.Sent);
        Assert.Equal((subject, "boss@example.com"), mail);
    }

    [Fact]
    public async Task A_running_update_is_not_reported()
    {
        var svc = Service();
        WriteStatus(new { id = "r1", action = "update", state = "running", fromVersion = "2.8", toVersion = "2.9", requestedBy = "Root" });

        Assert.False(await svc.ReportAsync());
        Assert.Empty(_email.Sent);
    }

    [Fact]
    public async Task Update_endpoints_are_admin_only()
    {
        var http = new DefaultHttpContext();

        var result = await ApiEndpoints.UploadPackageAsync(http.Request, FakeUser.Editor("Ed"), Service(), default);

        Assert.Equal(403, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }
}
