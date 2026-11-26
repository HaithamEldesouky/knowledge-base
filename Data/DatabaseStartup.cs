using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Data;

/// <summary>Runs the database-side startup work: migrate, seed, then one-time backfills.</summary>
public static class DatabaseStartup
{
    /// <summary>Apply migrations / create the database on startup.</summary>
    public static void InitializeDatabase(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.Migrate();
        var seedPassword = app.Configuration["Auth:SeedPassword"] ?? "Change_me_on_first_run!";
        SeedData.EnsureSeeded(db, seedPassword);

        // Index any attachments uploaded before full-text search existed (runs once).
        var storage = scope.ServiceProvider.GetRequiredService<FileStorageService>();
        var extractor = scope.ServiceProvider.GetRequiredService<AttachmentTextExtractor>();
        StartupBackfills.BackfillAttachmentText(db, storage, extractor);

        // Transcripts for featured-video captions attached outside a save (e.g. straight in the DB).
        StartupBackfills.BackfillVideoTranscripts(db, scope.ServiceProvider.GetRequiredService<FeaturedVideoService>());

        // Give every thumbnail-less content item a category cover (e.g. Solutions migrated from FAQs).
        StartupBackfills.BackfillThumbnails(db);

        // Move a legacy single API key into the multi-key ApiKeys table.
        StartupBackfills.BackfillApiKeys(db);

        // Mirror the configured update path to a file deploy/update.ps1 can read, in case an
        // upgrade changed the default and no admin has opened Settings since.
        var contentRoot = scope.ServiceProvider.GetRequiredService<IWebHostEnvironment>().ContentRootPath;
        SyncUpdatePathFile(db, contentRoot);

        // Bring the semantic index up to date in the background: content that reached kb.db
        // without a save (restored straight into App_Data on the server, or edited in the DB)
        // has no vector yet. RebuildAsync embeds only what is missing or changed.
        _ = Task.Run(async () =>
        {
            try
            {
                using var bg = app.Services.CreateScope();
                var index = bg.ServiceProvider.GetRequiredService<SearchIndexService>();
                if (index.Available) await index.RebuildAsync();
            }
            catch (Exception ex) { app.Logger.LogWarning(ex, "Startup refresh of the semantic index failed."); }
        });
    }

    /// <summary>Write App_Data/update-path.txt from AppSetting.UpdatePath, so deploy/update.ps1
    /// can read it. Idempotent (skips the write when the file already matches) — called both here
    /// on startup and from the Settings page handler on save.</summary>
    public static void SyncUpdatePathFile(AppDbContext db, string contentRootPath)
    {
        var path = db.Settings.Find(1)?.UpdatePath;
        if (string.IsNullOrWhiteSpace(path)) path = "dist";
        var file = Path.Combine(contentRootPath, "App_Data", "update-path.txt");
        if (File.Exists(file) && File.ReadAllText(file) == path) return;
        Directory.CreateDirectory(Path.Combine(contentRootPath, "App_Data"));
        File.WriteAllText(file, path);
    }
}
