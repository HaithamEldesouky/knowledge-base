using System.Security.Claims;

namespace ITKnowledgeBase.Services;

/// <summary>Who the current request is, and what they may do. Rights are per-user capabilities
/// (see <see cref="Capabilities"/>); an admin holds all of them and is additionally the only
/// account that may manage users and settings.</summary>
public interface IUserContext
{
    string Name { get; }      // display name
    string Username { get; }  // login id (favorites key)
    bool IsAuthenticated { get; }
    bool CanRead { get; }    // may see content
    bool CanWrite { get; }   // may create/edit content
    bool CanDelete { get; }  // may delete content
    bool IsMentor { get; }   // may carry out newcomer duties
    bool IsAdmin { get; }    // full rights; manages users + settings; the only approver (of every card left on "Any admin" — ADR 0007)
}

/// <summary>
/// Config-driven (Auth:Mode):
///  - "Local"   (default): cookie login against the Users table; capabilities come from the
///               capability claims stamped at sign-in.
///  - "Windows": Negotiate/AD; members of Auth:EditorGroups may write and delete, everyone
///               authenticated may read. The Users table isn't consulted, so there are no
///               per-user capabilities to read and Mentor is never granted.
///  - "Open":    no login; everyone is an admin and the name is Auth:DevUser.
/// </summary>
public class UserContext : IUserContext
{
    private readonly string _mode;
    private readonly string _devUser;
    private readonly string[] _editorGroups;
    private readonly IHttpContextAccessor _http;

    public UserContext(IConfiguration config, IHttpContextAccessor http)
    {
        _http = http;
        _mode = string.IsNullOrWhiteSpace(config["Auth:Mode"]) ? "Local" : config["Auth:Mode"]!;
        _devUser = string.IsNullOrWhiteSpace(config["Auth:DevUser"]) ? "IT Staff" : config["Auth:DevUser"]!;
        _editorGroups = config.GetSection("Auth:EditorGroups").Get<string[]>() ?? Array.Empty<string>();
    }

    private bool Open => string.Equals(_mode, "Open", StringComparison.OrdinalIgnoreCase);
    private bool Windows => string.Equals(_mode, "Windows", StringComparison.OrdinalIgnoreCase);
    private ClaimsPrincipal? User => _http.HttpContext?.User;
    private bool SignedIn => User?.Identity?.IsAuthenticated == true;

    public bool IsAuthenticated => Open || SignedIn;

    public string Name
    {
        get
        {
            if (Open) return _devUser;
            var name = User?.Identity?.Name;
            return string.IsNullOrWhiteSpace(name) ? "Unknown" : name;
        }
    }

    public string Username
    {
        get
        {
            if (Open) return _devUser;
            return User?.FindFirst("username")?.Value ?? User?.Identity?.Name ?? "unknown";
        }
    }

    public bool CanRead => Holds(Capabilities.Read);
    public bool CanWrite => Holds(Capabilities.Write);
    public bool CanDelete => Holds(Capabilities.Delete);
    public bool IsMentor => Holds(Capabilities.Mentor);

    public bool IsAdmin => Open || (SignedIn && User!.IsInRole("Admin"));

    /// <summary>Does the current user hold one capability? Admins hold every one.</summary>
    private bool Holds(string capability)
    {
        if (Open) return true;
        if (!SignedIn) return false;
        if (User!.IsInRole("Admin")) return true;
        if (Windows) return WindowsGrants(capability);
        if (User.HasClaim(Capabilities.StampClaimType, Capabilities.Stamp))
            return User.HasClaim(Capabilities.ClaimType, capability);
        return LegacyRoleGrants(capability);
    }

    // Windows/AD has no per-user capability store: anyone authenticated reads, and the configured
    // editor groups (or any authenticated user, when the list is empty) write and delete.
    private bool WindowsGrants(string capability) => capability switch
    {
        Capabilities.Read => true,
        Capabilities.Write or Capabilities.Delete => _editorGroups.Length == 0 || _editorGroups.Any(g => User!.IsInRole(g)),
        _ => false,
    };

    // A cookie issued before capabilities existed carries only the old role. Map it the same way
    // the migration mapped the stored accounts, so sessions keep working until the next sign-in.
    private bool LegacyRoleGrants(string capability) => capability switch
    {
        Capabilities.Read => true,
        Capabilities.Write => User!.IsInRole("Editor"),
        _ => false, // Delete and Mentor are new grants an admin makes explicitly
    };
}
