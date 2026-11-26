using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ITKnowledgeBase.Pages;

/// <summary>The page shown when the Read gate, or a handler's own capability check, refuses access.
/// Its buttons come from <see cref="HomePage"/>, the one rule for where a user belongs: a user who
/// holds Read gets the usual "Back to home", a Read-less mentor or paired newcomer the Newcomer page
/// the Read gate still lets them open, and a user with no home yet the explanation and Sign out —
/// never a button that loops straight back here.</summary>
public class AccessDeniedModel : PageModel
{
    private readonly IUserContext _user;
    private readonly HomePage _home;

    public AccessDeniedModel(IUserContext user, HomePage home) { _user = user; _home = home; }

    public bool CanRead => _user.CanRead;

    /// <summary>The user can already edit (an admin holds it too), so "editing is restricted" is not
    /// why they were refused.</summary>
    public bool CanWrite => _user.CanWrite;

    /// <summary>Where this user belongs, or null when they have nowhere yet.</summary>
    public string? Home { get; private set; }

    /// <summary>The label for the <see cref="Home"/> button.</summary>
    public string HomeLabel => HomePage.LabelFor(Home);

    /// <summary>A Read-less user whose home is one of the Newcomer pages — the only ones the Read
    /// gate still lets them open, so the only link worth offering them here.</summary>
    public bool ShowNewcomerLink => Home is "/GetStarted/Index" or "/GetStarted/Mentees";

    /// <summary>A user the gate lets nowhere — only ever a signed-in one, since an anonymous
    /// visitor's home is the home page. The page has to say why, not just refuse.</summary>
    public bool HasNoHome => Home is null;

    public async Task OnGetAsync(CancellationToken ct) => Home = await _home.HomeForAsync(_user, ct);
}
