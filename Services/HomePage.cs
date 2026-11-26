using ITKnowledgeBase.Data;

namespace ITKnowledgeBase.Services;

/// <summary>Where one user's "home" is — the single rule every place that sends a signed-in user
/// home reads: sign-in, the forced first password change, the header logo, the buttons on
/// Access denied and the Read gate when it refuses the site root. The home page itself needs Read, so a user without it goes to the Newcomer page
/// the Read gate still lets them open; a user the gate lets nowhere has no home at all
/// (<c>null</c>) and is told so on Access denied. The pairing question is answered by
/// <see cref="ReadGate.IsPairedNewcomerAsync"/>, so routing and the gate can never disagree.</summary>
public class HomePage
{
    private readonly AppDbContext _db;
    public HomePage(AppDbContext db) => _db = db;

    /// <summary>A Read-less paired newcomer's home: their own checklist. Named so the header's
    /// Newcomer menu entry can recognise that case off this rule's answer.</summary>
    public const string NewcomerChecklist = "/GetStarted/Index";

    /// <summary>What Access denied tells a signed-in user who has no home yet.</summary>
    public const string NoHomeMessage =
        "Your account has no access yet. Ask an IT admin to give you Read or pair you with a mentor.";

    /// <summary>The page this request's user should land on, or <c>null</c> when they have none
    /// yet. An anonymous visitor's home is the home page: they are not behind the Read gate, and
    /// following it signs them in first.</summary>
    public Task<string?> HomeForAsync(IUserContext user, CancellationToken ct = default) =>
        user.IsAuthenticated
            ? HomeForAsync(user.Username, user.CanRead, user.IsMentor, ct)
            : Task.FromResult<string?>("/Index");

    /// <summary>The page an account should land on, or <c>null</c> when it has none yet. Takes the
    /// capabilities rather than an <see cref="IUserContext"/> for sign-in, which knows the account
    /// it just verified but is not yet running as them.</summary>
    public async Task<string?> HomeForAsync(string username, bool canRead, bool isMentor,
        CancellationToken ct = default)
    {
        if (canRead) return "/Index";
        if (isMentor) return "/GetStarted/Mentees";
        return await ReadGate.IsPairedNewcomerAsync(_db, username, ct) ? NewcomerChecklist : null;
    }

    /// <summary>Where the Read gate sends a request it refuses. The site root is where a bookmark and
    /// the sign-in after an expired session land (Login follows <c>?ReturnUrl=/</c>), so a user refused
    /// there goes to their own home; anything else they cannot open, and a user with no home, gets
    /// Access denied.</summary>
    public async Task<string> RefusedRedirectAsync(PathString path, IUserContext user, CancellationToken ct = default)
    {
        var siteRoot = path == "/" || path.Equals("/Index", StringComparison.OrdinalIgnoreCase);
        return siteRoot && await HomeForAsync(user, ct) is { } home ? home : "/AccessDenied";
    }

    /// <summary>What to call a home page on a button pointing at it.</summary>
    public static string LabelFor(string? page) => page switch
    {
        "/GetStarted/Mentees" => "My newcomers",
        NewcomerChecklist => "Newcomer",
        _ => "Back to home",
    };
}
