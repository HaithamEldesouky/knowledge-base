using System.IO.Compression;
using System.Text.Json;
using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;

namespace ITKnowledgeBase.Services;

/// <summary>
/// Updates the app from Account &amp; settings. The app cannot replace its own files while it
/// runs, so it only prepares: it checks a package, takes a backup and writes a request under
/// App_Data/update; <c>deploy/update-helper.ps1</c>, a SYSTEM scheduled task on the server, picks the
/// request up, runs <c>update.ps1</c> and rolls back when the site does not come back. This class owns
/// the app's half of that hand-off; <c>UpdateService.Report.cs</c> tells admins how it ended.
/// </summary>
public sealed partial class UpdateService
{
    /// <summary>The helper runs every minute; a heartbeat older than this means it is not installed
    /// (or the scheduled task is disabled), so the card refuses to queue work nobody will do.</summary>
    public static readonly TimeSpan HelperTimeout = TimeSpan.FromMinutes(3);

    /// <summary>Pre-update backups kept; older ones are deleted (the one a rollback needs is always kept).</summary>
    public const int BackupsKept = 3;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string _root;
    private readonly string _installedVersion;
    private readonly BackupService _backup;
    private readonly ActivityService _activity;
    private readonly EmailService _email;
    private readonly AppDbContext _db;

    /// <param name="contentRoot">The site root (App_Data and deploy sit under it).</param>
    /// <param name="installedVersion">AppInfo:Version of the running app.</param>
    public UpdateService(string contentRoot, string installedVersion, BackupService backup,
        ActivityService activity, EmailService email, AppDbContext db)
    {
        _root = Path.Combine(contentRoot, "App_Data", "update"); _installedVersion = installedVersion;
        _backup = backup; _activity = activity; _email = email; _db = db;
    }

    private string PackagesDir => Path.Combine(_root, "packages");
    private string BackupsDir => Path.Combine(_root, "backups");
    private string StagedFile => Path.Combine(_root, "staged.json");
    private string RequestFile => Path.Combine(_root, "request.json");
    private string StatusFile => Path.Combine(_root, "status.json");
    private string HeartbeatFile => Path.Combine(_root, "helper.json");
    private string ReportedFile => Path.Combine(_root, "reported.txt");
    /// <summary>The helper's transcript of its last run, shown to admins when something failed.</summary>
    public string LogFile => Path.Combine(_root, "last-run.log");

    public UpdateState GetState()
    {
        var seen = Read<Heartbeat>(HeartbeatFile)?.LastRun;
        var staged = Read<StagedPackage>(StagedFile);
        if (staged != null && !File.Exists(Path.Combine(_root, staged.File))) staged = null;
        return new UpdateState(_installedVersion, seen != null && DateTime.UtcNow - seen < HelperTimeout, seen,
            staged, staged == null ? null : KindOf(staged.Version), Read<UpdateRequest>(RequestFile), Read<UpdateStatus>(StatusFile));
    }

    /// <summary>"update", "reinstall" or "downgrade": how <paramref name="version"/> compares to what runs now.</summary>
    public string KindOf(string version)
    {
        if (string.Equals(version, _installedVersion, StringComparison.OrdinalIgnoreCase)) return "reinstall";
        return Core(version) is { } v && Core(_installedVersion) is { } cur && v < cur ? "downgrade" : "update";
    }

    /// <summary>Receive a package (an upload or a GitHub download, written by <paramref name="write"/>),
    /// check it is one of ours and that the disk can take the update, and keep it as the staged package.
    /// Throws <see cref="InvalidOperationException"/> with the reason when it is refused; nothing is kept.</summary>
    public async Task<StagedPackage> StageAsync(Func<Stream, Task> write, string source, string actor, CancellationToken ct = default)
    {
        EnsureIdle();
        Directory.CreateDirectory(PackagesDir);
        var incoming = Path.Combine(PackagesDir, $"incoming-{Guid.NewGuid():N}.zip");
        try
        {
            await using (var fs = File.Create(incoming)) await write(fs);
            var version = ReadPackageVersion(incoming);
            EnsureDiskSpace(new FileInfo(incoming).Length);

            // One staged package at a time: a new one replaces whatever was waiting.
            foreach (var old in Directory.GetFiles(PackagesDir, "ITKnowledgeBase-*.zip")) File.Delete(old);
            var name = $"ITKnowledgeBase-{version}-win-x64.zip";
            File.Move(incoming, Path.Combine(PackagesDir, name));
            var staged = new StagedPackage("packages/" + name, version, source, actor, DateTime.UtcNow);
            Write(StagedFile, staged);
            return staged;
        }
        finally { if (File.Exists(incoming)) File.Delete(incoming); }
    }

    /// <summary>Queue the staged package for the helper: take the pre-update backup first, then write the request.</summary>
    public async Task<UpdateRequest> StartAsync(string actor, CancellationToken ct = default)
    {
        EnsureIdle(); EnsureHelper();
        var staged = GetState().Staged ?? throw new InvalidOperationException("Upload or download a package first.");
        var kind = KindOf(staged.Version);
        var backup = await BackupAsync($"pre-update-{_installedVersion}-to-{staged.Version}", ct);
        var request = new UpdateRequest(Guid.NewGuid().ToString("N"), "update", staged.File, _installedVersion,
            staged.Version, kind == "reinstall", kind == "downgrade", backup, actor, DateTime.UtcNow);
        Write(RequestFile, request);
        File.Delete(StagedFile);
        await _activity.LogAsync("Update requested", "System", 0, $"Version {_installedVersion} → {staged.Version}", actor);
        return request;
    }

    /// <summary>Queue a rollback to the version the last update replaced. A backup of today's data is
    /// taken first, so a rollback made by mistake loses nothing for good.</summary>
    public async Task<UpdateRequest> RollbackAsync(string actor, CancellationToken ct = default)
    {
        EnsureIdle(); EnsureHelper();
        var previous = GetState().Last?.Previous ?? throw new InvalidOperationException("There is no previous version to roll back to.");
        var safety = await BackupAsync($"pre-rollback-{_installedVersion}-to-{previous.Version}", ct);
        var request = new UpdateRequest(Guid.NewGuid().ToString("N"), "rollback", null, _installedVersion,
            previous.Version, false, true, safety, actor, DateTime.UtcNow);
        Write(RequestFile, request);
        await _activity.LogAsync("Rollback requested", "System", 0, $"Version {_installedVersion} → {previous.Version}", actor);
        return request;
    }

    /// <summary>Withdraw a request the helper has not picked up yet, or drop the staged package.</summary>
    public bool Cancel()
    {
        var s = GetState();
        if (s.Pending != null && s.Last?.Id != s.Pending.Id) { File.Delete(RequestFile); return true; }
        if (s.Pending == null && s.Staged != null)
        {
            File.Delete(Path.Combine(_root, s.Staged.File)); File.Delete(StagedFile); return true;
        }
        return false;
    }

    /// <summary>The version in a package's manifest; refuses a zip that is not an IT Knowledge Base package.</summary>
    public static string ReadPackageVersion(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            ZipArchiveEntry? Root(string name) => zip.Entries.FirstOrDefault(e => e.FullName.Equals(name, StringComparison.OrdinalIgnoreCase));
            var manifest = Root("package.manifest.json");
            if (manifest == null || Root("web.config") == null || Root("ITKnowledgeBase.dll") == null)
                throw new InvalidOperationException("This zip is not an IT Knowledge Base package (use the ITKnowledgeBase-x.y-win-x64.zip from a release).");
            using var reader = new StreamReader(manifest.Open());
            var m = JsonSerializer.Deserialize<Manifest>(reader.ReadToEnd(), Json);
            if (m?.Product != "ITKnowledgeBase" || string.IsNullOrWhiteSpace(m.Version) || Core(m.Version) == null)
                throw new InvalidOperationException("The package's manifest has no valid version.");
            return m.Version.Trim();
        }
        catch (InvalidDataException) { throw new InvalidOperationException("The file is not a readable zip."); }
        catch (JsonException) { throw new InvalidOperationException("The package's manifest is unreadable."); }
    }

    private async Task<string> BackupAsync(string label, CancellationToken ct)
    {
        Directory.CreateDirectory(BackupsDir);
        var name = $"{label}-{DateTime.Now:yyyyMMdd-HHmmss}.zip";
        await _backup.CreateFileAsync(Path.Combine(BackupsDir, name), ct);
        var keep = GetState().Last?.Previous?.Backup;
        foreach (var old in new DirectoryInfo(BackupsDir).GetFiles("*.zip").OrderByDescending(f => f.LastWriteTimeUtc).Skip(BackupsKept))
            if (!string.Equals("backups/" + old.Name, keep, StringComparison.OrdinalIgnoreCase)) old.Delete();
        return "backups/" + name;
    }

    private void EnsureIdle()
    {
        var s = GetState();
        if (s.Pending != null || s.Last?.State == "running")
            throw new InvalidOperationException("An update is already in progress.");
    }

    private void EnsureHelper()
    {
        if (!GetState().HelperReady)
            throw new InvalidOperationException("The server's update helper is not running. Run deploy\\update.ps1 -Reinstall once on the server to set it up.");
    }

    /// <summary>Room for the package, its extracted copy, a snapshot of the current app and a backup of the data.</summary>
    private void EnsureDiskSpace(long packageBytes)
    {
        var dataBytes = DirSize(Path.GetDirectoryName(_root)!, skip: _root);
        var need = packageBytes * 4 + dataBytes;
        var free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(_root))!).AvailableFreeSpace;
        if (free < need)
            throw new InvalidOperationException($"Not enough free disk space on the server: the update needs about {need / 1048576:N0} MB, {free / 1048576:N0} MB is free.");
    }

    private static long DirSize(string dir, string skip) => !Directory.Exists(dir) ? 0 :
        Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .Where(f => !f.StartsWith(skip, StringComparison.OrdinalIgnoreCase)).Sum(f => new FileInfo(f).Length);

    private static Version? Core(string v) => Version.TryParse(v.Split('-', '+')[0].Trim(), out var r) ? r : null;

    private T? Read<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : null; }
        catch (Exception e) when (e is JsonException or IOException) { return null; }
    }

    private void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(path, JsonSerializer.Serialize(value, Json));
    }

    private sealed record Heartbeat(DateTime? LastRun);
    private sealed record Manifest(string? Product, string? Version);
}
