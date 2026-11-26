using Microsoft.AspNetCore.DataProtection;
using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Services;

/// <summary>Registers the app's own services (DB context, domain services, rate limiting,
/// upload limits) — everything that doesn't depend on the chosen auth mode.</summary>
public static class ServiceRegistration
{
    public static IServiceCollection AddKbServices(this IServiceCollection services, IWebHostEnvironment env)
    {
        // --- Data directory (holds the SQLite DB + uploaded media, kept out of wwwroot) ---
        var dataDir = Path.Combine(env.ContentRootPath, "App_Data");
        Directory.CreateDirectory(dataDir);
        var dbPath = Path.Combine(dataDir, "kb.db");

        services.AddSingleton<SearchIndexInterceptor>();
        services.AddSingleton<CategoryCoverInterceptor>();
        services.AddDbContext<AppDbContext>((sp, options) => options
            .UseSqlite($"Data Source={dbPath}")
            // A content item saved without a picture gets its category cover; then the semantic
            // index refreshes after any content/attachment change.
            .AddInterceptors(sp.GetRequiredService<CategoryCoverInterceptor>(), sp.GetRequiredService<SearchIndexInterceptor>())
            // ProjectEditor requires a Project, which carries the draft query filter; we only ever
            // load editors through the (filtered) Project, so this interaction is safe here.
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning)));
        services.AddSingleton<FileStorageService>();
        services.AddSingleton<HtmlSanitizerService>();
        services.AddSingleton<FeaturedVideoService>();
        services.AddHttpContextAccessor();
        services.AddScoped<IUserContext, UserContext>();
        services.AddScoped<HomePage>();
        services.AddScoped<RevisionService>();
        services.AddScoped<ApprovalService>();
        services.AddScoped<ContentService>();
        services.AddScoped<LinkService>();
        services.AddScoped<ArticleTransferService>();
        services.AddScoped<NotificationService>();
        services.AddScoped<ListService>();
        services.AddSingleton<AttachmentTextExtractor>();
        services.AddScoped<EmailService>();
        services.AddScoped<ActivityService>();
        services.AddScoped<SearchIndexService>();
        services.AddScoped<RoadmapPlan>();
        services.AddScoped<RoadmapService>();
        services.AddScoped<MentorService>();
        services.AddScoped<UserDeletionService>();
        services.AddScoped<SessionValidator>();
        services.AddScoped<ReviewService>();
        services.AddSingleton<BackupService>(sp =>
        {
            var storage = sp.GetRequiredService<FileStorageService>();
            return new BackupService(Path.Combine(env.ContentRootPath, "App_Data", "kb.db"), storage.UploadRoot);
        });
        services.AddScoped(sp => new UpdateService(env.ContentRootPath,
            sp.GetRequiredService<IConfiguration>()["AppInfo:Version"] ?? "",
            sp.GetRequiredService<BackupService>(), sp.GetRequiredService<ActivityService>(),
            sp.GetRequiredService<EmailService>(), sp.GetRequiredService<AppDbContext>()));
        services.AddHostedService<UpdateReporter>();
        // Sign-in cookies are encrypted with the data-protection key ring. Kept in App_Data (which
        // every update preserves) rather than in memory or the app pool's profile, so people stay
        // signed in across an update or an app pool restart. DPAPI encrypts the keys at rest.
        var keyRing = services.AddDataProtection().SetApplicationName("ITKnowledgeBase")
            .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(env.ContentRootPath, "App_Data", "keys")));
        if (OperatingSystem.IsWindows()) keyRing.ProtectKeysWithDpapi();
        services.AddHttpClient<GitHubReleases>();
        services.AddSingleton<EmbeddingService>(sp =>
        {
            var log = sp.GetRequiredService<ILogger<EmbeddingService>>();
            return new EmbeddingService(Path.Combine(env.ContentRootPath, "ml-models", EmbeddingService.ModelId), log);
        });

        // Rate limiting for the public API: 120 requests/minute, partitioned per API key (or IP).
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("api-v1", http =>
            {
                var partition = ApiRatePartition(http);
                return System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(partition,
                    _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 120,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    });
            });
            // A rejected request gets a Retry-After header and a short JSON body, not an empty 429.
            options.OnRejected = (context, ct) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = "60";
                context.HttpContext.Response.ContentType = "application/json";
                return new ValueTask(context.HttpContext.Response.WriteAsync(
                    "{\"error\":\"Too many requests\"}", ct));
            };
        });

        services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
        {
            o.MultipartBodyLengthLimit = FileStorageService.MaxBytes;
        });

        // Kestrel and IIS cut every request off at ~28.6 MB by default, losing all files in it.
        // IIS's own request filter is raised to the same figure in web.config.
        services.Configure<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions>(o =>
            o.Limits.MaxRequestBodySize = MaxRequestBytes);
        services.Configure<Microsoft.AspNetCore.Builder.IISServerOptions>(o =>
            o.MaxRequestBodySize = MaxRequestBytes);

        return services;
    }

    /// <summary>The largest request body accepted: one file at the 200 MB design limit plus 1 MB
    /// for the multipart envelope. The app enforces it; IIS request filtering (web.config) is set
    /// higher, to the restore limit, and leaves the per-request limit to the app.</summary>
    public const long MaxRequestBytes = FileStorageService.MaxBytes + 1024 * 1024;

    /// <summary>The rate-limit bucket for an API request: the key's hash when the X-Api-Key header
    /// matches a non-revoked key, otherwise the client IP — so guessing keys shares one bucket.</summary>
    public static string ApiRatePartition(HttpContext http)
    {
        var ip = "ip:" + (http.Connection.RemoteIpAddress?.ToString() ?? "anon");
        var provided = http.Request.Headers["X-Api-Key"].ToString();
        if (string.IsNullOrEmpty(provided)) return ip;

        var db = http.RequestServices.GetRequiredService<AppDbContext>();
        var hash = ApiKey.Hash(provided);
        var valid = db.ApiKeys.AsNoTracking().Any(k => !k.Revoked && k.KeyHash == hash);
        return valid ? "key:" + hash : ip;
    }
}
