using ITKnowledgeBase.Data;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;

namespace Tests;

/// <summary>A configurable stand-in for the request user. The factories are the capability sets
/// the app ships with; set the properties directly for anything else.</summary>
public sealed class FakeUser : IUserContext
{
    public string Name { get; set; } = "Tester";
    public string Username { get; set; } = "tester";
    public bool IsAuthenticated { get; set; } = true;
    public bool CanRead { get; set; } = true;
    public bool CanWrite { get; set; } = true;
    public bool CanDelete { get; set; } = true;
    public bool IsMentor { get; set; } = false;
    public bool IsAdmin { get; set; } = false;

    /// <summary>Read + Write + Delete, but not an admin.</summary>
    public static FakeUser Editor(string name) => For(name);

    /// <summary>Every capability, plus admin rights.</summary>
    public static FakeUser Admin(string name) => For(name, isAdmin: true, mentor: true);

    /// <summary>Read only.</summary>
    public static FakeUser Viewer(string name) => For(name, write: false, delete: false);

    private static FakeUser For(string name, bool read = true, bool write = true, bool delete = true,
        bool mentor = false, bool isAdmin = false) =>
        new()
        {
            Name = name,
            Username = name.ToLowerInvariant(),
            CanRead = read, CanWrite = write, CanDelete = delete, IsMentor = mentor, IsAdmin = isAdmin
        };
}

/// <summary>An open in-memory SQLite AppDbContext, seeded via EnsureCreated. Dispose closes the DB.</summary>
public sealed class TestDb : IDisposable
{
    private readonly SqliteConnection _conn;
    public AppDbContext Db { get; }

    public TestDb(IUserContext user)
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_conn)
            .ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning))
            .Options;
        Db = new AppDbContext(opts, user);
        Db.Database.EnsureCreated();
    }

    /// <summary>A second context over the same in-memory DB, as a different user (fresh tracking + filters).</summary>
    public AppDbContext As(IUserContext user)
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_conn)
            .ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning))
            .Options;
        return new AppDbContext(opts, user);
    }

    public void Dispose() { Db.Dispose(); _conn.Dispose(); }
}

/// <summary>Reads a repo file by walking up from <see cref="AppContext.BaseDirectory"/> until the
/// relative path exists, for tests that pin markup in a .cshtml the app doesn't expose at runtime.</summary>
public static class RepoFile
{
    public static string Read(params string[] relativeParts) => File.ReadAllText(Locate(relativeParts));

    /// <summary>The full path of a repo file, found the same way as <see cref="Read"/>.</summary>
    public static string Locate(params string[] relativeParts)
    {
        var relative = Path.Combine(relativeParts);
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, relative)))
            dir = Path.GetDirectoryName(dir);
        return Path.Combine(dir!, relative);
    }
}

/// <summary>A stand-in <see cref="IUrlHelper"/> that just echoes "/" for anything asked of it,
/// for page models under test whose handler touches Url but doesn't care what it returns.</summary>
internal sealed class FakeUrl : IUrlHelper
{
    public ActionContext ActionContext => null!;
    public string? Action(UrlActionContext c) => "/";
    public string? Content(string? contentPath) => contentPath;
    public bool IsLocalUrl(string? url) => true;
    public string? RouteUrl(UrlRouteContext c) => "/";
    public string? Link(string? routeName, object? values) => "/";
}

/// <summary>An <see cref="ITempDataProvider"/> that keeps nothing, for building a
/// <see cref="TempDataDictionary"/> in a test without a real request pipeline.</summary>
internal sealed class NoTempDataStore : ITempDataProvider
{
    public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
    public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
}

/// <summary>A content root under the temp folder, for the services that need one. Each instance gets
/// its own folder, so test classes running in parallel never see each other's uploads; the folders are
/// deleted, best effort, when the test process exits.</summary>
public sealed class TempEnv : IWebHostEnvironment
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "kb-service-tests");
    private static readonly List<string> Created = new();

    static TempEnv() => AppDomain.CurrentDomain.ProcessExit += (_, _) => CleanUp();

    private static string NewRoot()
    {
        var path = Path.Combine(Root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        lock (Created) Created.Add(path);
        return path;
    }

    private static void CleanUp()
    {
        lock (Created)
            foreach (var path in Created)
                try { Directory.Delete(path, recursive: true); } catch { /* best effort */ }
    }

    public string ContentRootPath { get; set; } = NewRoot();
    public string WebRootPath { get; set; } = "";
    public string EnvironmentName { get; set; } = "Test";
    public string ApplicationName { get; set; } = "Tests";
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}

/// <summary>The featured-video service over the temp content root's upload folder.</summary>
public static class TestVideo
{
    public static FeaturedVideoService Service() =>
        new(new FileStorageService(new TempEnv(), NullLogger<FileStorageService>.Instance));
}

/// <summary>The newcomer roadmap wired the way the app wires it: one <see cref="RoadmapPlan"/>
/// shared by the mentor side and the step service, so checklists and progress counts agree.</summary>
public sealed class TestRoadmap
{
    public RoadmapPlan Plan { get; }
    public MentorService Mentors { get; }
    public RoadmapService Roadmap { get; }

    public TestRoadmap(AppDbContext db, IUserContext user, EmailService email)
    {
        Plan = new RoadmapPlan(db);
        Mentors = new MentorService(db, user, email, new NotificationService(db), Plan);
        Roadmap = new RoadmapService(db,
            new FileStorageService(new TempEnv(), NullLogger<FileStorageService>.Instance), Mentors, Plan);
    }

    public TestRoadmap(AppDbContext db, IUserContext user)
        : this(db, user, new EmailService(db, new HttpContextAccessor(), NullLogger<EmailService>.Instance)) { }
}

/// <summary>The write pipeline wired the way the app wires it: ContentService submits to
/// ApprovalService, and ApprovalService reaches back for ContentService when it applies an
/// approved change.</summary>
public sealed class TestServices
{
    public ContentService Content { get; }
    public ApprovalService Approvals { get; }

    /// <summary>The upload folder these services write to — a test that plants or checks a file
    /// has to use this one, since every <see cref="TempEnv"/> has a root of its own.</summary>
    public FileStorageService Storage { get; }

    public TestServices(AppDbContext db, IUserContext user)
    {
        var storage = Storage = new FileStorageService(new TempEnv(), NullLogger<FileStorageService>.Instance);
        var activity = new ActivityService(db, user, NullLogger<ActivityService>.Instance);
        var notifications = new NotificationService(db);
        var email = new EmailService(db, new HttpContextAccessor(), NullLogger<EmailService>.Instance);
        Approvals = new ApprovalService(db, user, activity, email, notifications,
            new LinkService(db), storage, new Resolver(() => Content!));
        Content = new ContentService(db, storage, new RevisionService(db), user, activity, email, Approvals);
    }

    /// <summary>Hands out the one service ApprovalService resolves lazily.</summary>
    /// <remarks>And the sanitiser, which edit-then-approve resolves to compare HTML fields.</remarks>
    private sealed class Resolver : IServiceProvider
    {
        private readonly Func<ContentService> _content;
        public Resolver(Func<ContentService> content) => _content = content;
        public object? GetService(Type serviceType) =>
            serviceType == typeof(ContentService) ? _content()
            : serviceType == typeof(HtmlSanitizerService) ? new HtmlSanitizerService() : null;
    }
}
