using ITKnowledgeBase.Data;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ITKnowledgeBase.Pages.Account;

public partial class SettingsModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly IUserContext _user;
    private readonly EmailService _email;
    private readonly IConfiguration _config;
    private readonly IWebHostEnvironment _env;
    private readonly MentorService _mentors;
    private readonly UserDeletionService _deletions;
    public SettingsModel(AppDbContext db, IUserContext user, EmailService email, IConfiguration config,
        IWebHostEnvironment env, MentorService mentors, UserDeletionService deletions)
    {
        _db = db; _user = user; _email = email; _config = config; _env = env; _mentors = mentors; _deletions = deletions;
    }

    /// <summary>Temporary password given to new/reset accounts (from Auth:SeedPassword config).</summary>
    private string TempPassword => _config["Auth:SeedPassword"] ?? "Change_me_on_first_run!";

    public List<AppUser> Users { get; set; } = new();
    public List<ApiKey> ApiKeys { get; set; } = new();
    public AppSetting Config { get; set; } = new();
    public string CurrentUsername => _user.Username;
    public bool IsAdmin => _user.IsAdmin;
    public bool FirstLogin { get; set; }
    public bool MustChange { get; set; }

    /// <summary>The page's tabs in display order. Everything after "Account" is admin-only.</summary>
    public static readonly string[] Tabs = { "Account", "Users", "Permissions", "Integrations", "System" };

    /// <summary>The tab being shown, from <c>?tab=</c>.</summary>
    public string Tab { get; set; } = "Account";

    /// <summary>The tab to show for a requested <c>?tab=</c>: a known tab, matched case-insensitively,
    /// when the user may see it; otherwise "Account", the only tab a non-admin has.</summary>
    public static string ResolveTab(string? tab, bool isAdmin)
    {
        var match = Tabs.FirstOrDefault(t => string.Equals(t, tab, StringComparison.OrdinalIgnoreCase));
        return match is null || !isAdmin ? "Account" : match;
    }

    [BindProperty] public string? CurrentPassword { get; set; }
    [BindProperty] public string? NewPassword { get; set; }
    [BindProperty] public string? ConfirmPassword { get; set; }
    [BindProperty] public string? NewUsername { get; set; }
    [BindProperty] public string? NewDisplayName { get; set; }
    [BindProperty] public string? NewEmail { get; set; }
    [BindProperty] public string? NewTempPassword { get; set; }

    // Capabilities ticked on the "Add user" form (an unticked checkbox posts nothing = false).
    [BindProperty] public bool NewIsAdmin { get; set; }
    [BindProperty] public bool NewCanRead { get; set; }
    [BindProperty] public bool NewCanWrite { get; set; }
    [BindProperty] public bool NewCanDelete { get; set; }
    [BindProperty] public bool NewIsMentor { get; set; }
    [BindProperty] public AppSetting SettingsInput { get; set; } = new();
    [BindProperty] public string? TestEmailTo { get; set; }
    [BindProperty] public string? NewApiKeyName { get; set; }

    private async Task LoadAsync()
    {
        Users = await _db.Users.OrderBy(u => u.DisplayName).ToListAsync();
        ApiKeys = await _db.ApiKeys.OrderByDescending(k => k.CreatedAt).ToListAsync();
        Config = await _db.Settings.FindAsync(1) ?? new AppSetting();
        if (_user.IsAdmin) MentorAssignments = await _mentors.AssignmentsAsync();
        if (_user.IsAdmin) CardApprovers = await _db.CardApprovers.ToDictionaryAsync(a => a.Card, a => a.ApproverUsername);
        var me = await _db.Users.FindAsync(_user.Username);
        MustChange = me?.MustChangePassword ?? false;
    }

    private bool RequireAdmin(out IActionResult? redirect)
    {
        if (!_user.IsAdmin) { TempData["Err"] = "Only admins can do that."; redirect = RedirectToPage(); return false; }
        redirect = null; return true;
    }

    public async Task OnGetAsync(bool first = false, string? tab = null)
    {
        FirstLogin = first;
        Tab = ResolveTab(tab, _user.IsAdmin);
        await LoadAsync();
        SettingsInput = Config;
    }

    public async Task<IActionResult> OnPostChangePasswordAsync()
    {
        var me = await _db.Users.FindAsync(_user.Username);
        if (me is null) return RedirectToPage("/Account/Login");

        if (string.IsNullOrEmpty(CurrentPassword) || !PasswordHasher.Verify(CurrentPassword, me.PasswordHash))
            TempData["Err"] = "Your current password is incorrect.";
        else if (PasswordPolicy.Validate(NewPassword) is { } refused)
            TempData["Err"] = refused;
        else if (NewPassword != ConfirmPassword)
            TempData["Err"] = "New password and confirmation do not match.";
        else
        {
            me.ChangePassword(PasswordHasher.Hash(NewPassword));
            await _db.SaveChangesAsync();
            await ChangePasswordModel.ReissueCookieAsync(HttpContext, me.SecurityStamp);
            TempData["Msg"] = "Your password has been changed.";
        }
        return RedirectToPage();
    }
}
