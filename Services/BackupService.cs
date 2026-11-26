using System.IO.Compression;
using Microsoft.Data.Sqlite;

namespace ITKnowledgeBase.Services;

/// <summary>
/// Creates and restores a single-zip snapshot of the whole KB — the SQLite database
/// (a consistent copy via <c>VACUUM INTO</c>) plus everything under App_Data/uploads.
/// Extracted from the /api/backup and /api/restore endpoints so the round-trip can be tested.
/// </summary>
public sealed class BackupService
{
    private readonly string _dbPath;
    private readonly string _uploadsPath;

    /// <param name="dbPath">Full path to the live kb.db.</param>
    /// <param name="uploadsPath">Full path to the uploads folder (FileStorageService.UploadRoot).</param>
    public BackupService(string dbPath, string uploadsPath)
    {
        _dbPath = dbPath;
        _uploadsPath = uploadsPath;
    }

    /// <summary>Build a backup zip (kb.db + uploads/) as a byte array.</summary>
    public async Task<byte[]> CreateAsync(CancellationToken ct = default)
    {
        using var ms = new MemoryStream();
        await WriteAsync(ms, ct);
        return ms.ToArray();
    }

    /// <summary>Write the same backup zip straight to a file, for snapshots too large to hold in
    /// memory (the pre-update backup, which carries every uploaded video).</summary>
    public async Task CreateFileAsync(string path, CancellationToken ct = default)
    {
        await using var fs = File.Create(path);
        await WriteAsync(fs, ct);
    }

    private async Task WriteAsync(Stream output, CancellationToken ct)
    {
        var tempDb = Path.Combine(Path.GetTempPath(), $"kb-snapshot-{Guid.NewGuid():N}.db");

        // Consistent SQLite snapshot without stopping the app. VACUUM INTO reads the source
        // and writes a fresh, defragmented copy to the (server-generated) temp path; the single
        // quote is doubled defensively even though the path is never user input.
        await using (var conn = new SqliteConnection($"Data Source={_dbPath}"))
        {
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"VACUUM INTO '{tempDb.Replace("'", "''")}'";
            await cmd.ExecuteNonQueryAsync(ct);
        }

        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.CreateEntryFromFile(tempDb, "kb.db");
            if (Directory.Exists(_uploadsPath))
                foreach (var f in Directory.GetFiles(_uploadsPath))
                    zip.CreateEntryFromFile(f, "uploads/" + Path.GetFileName(f));
        }
        try { File.Delete(tempDb); } catch { /* temp file, best effort */ }
    }

    /// <summary>
    /// Restore from a backup zip: copy its kb.db over the live database (via SQLite's online
    /// backup API, so it works while the app holds the file open) and merge its uploads.
    /// Upload files not in the zip (added after the backup) are deleted.
    /// Throws <see cref="InvalidDataException"/> if the zip has no kb.db.
    /// </summary>
    public async Task RestoreAsync(Stream zipStream, CancellationToken ct = default)
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"kb-restore-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            var zipPath = Path.Combine(tmp, "in.zip");
            await using (var fs = File.Create(zipPath)) await zipStream.CopyToAsync(fs, ct);
            var xdir = Path.Combine(tmp, "x");
            ZipFile.ExtractToDirectory(zipPath, xdir);

            var srcDb = Path.Combine(xdir, "kb.db");
            if (!File.Exists(srcDb))
                throw new InvalidDataException("This zip is not a valid backup (no kb.db inside).");

            // Copy the backup database over the live one in place, via SQLite's online backup API.
            using (var src = new SqliteConnection($"Data Source={srcDb};Mode=ReadOnly"))
            using (var dest = new SqliteConnection($"Data Source={_dbPath}"))
            {
                src.Open();
                using (var check = src.CreateCommand()) { check.CommandText = "SELECT count(*) FROM sqlite_master"; check.ExecuteScalar(); }
                dest.Open();
                src.BackupDatabase(dest);
            }

            // Restore uploaded files (merge/overwrite).
            var upSrc = Path.Combine(xdir, "uploads");
            var kept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(upSrc))
            {
                Directory.CreateDirectory(_uploadsPath);
                foreach (var f in Directory.GetFiles(upSrc))
                {
                    var name = Path.GetFileName(f);
                    kept.Add(name);
                    File.Copy(f, Path.Combine(_uploadsPath, name), overwrite: true);
                }
            }

            // Drop uploads added after the backup was taken: the restored database no longer
            // points at them. Only top-level files, the same set CreateAsync puts in the zip.
            if (Directory.Exists(_uploadsPath))
                foreach (var f in Directory.GetFiles(_uploadsPath))
                    if (!kept.Contains(Path.GetFileName(f)))
                        File.Delete(f);
        }
        finally { try { Directory.Delete(tmp, true); } catch { /* temp dir, best effort */ } }
    }
}
