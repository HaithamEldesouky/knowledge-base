using System.Security.Claims;
using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace Tests;

/// <summary>How a stored account's capabilities reach a request, and what each one gates.</summary>
public class CapabilityTests
{
    // --- building a request user ------------------------------------------------------------
    private static IUserContext Ctx(string mode, ClaimsPrincipal principal, params string[] editorGroups)
    {
        var settings = new Dictionary<string, string?> { ["Auth:Mode"] = mode };
        for (int i = 0; i < editorGroups.Length; i++) settings[$"Auth:EditorGroups:{i}"] = editorGroups[i];
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new UserContext(config, new FixedContext(new DefaultHttpContext { User = principal }));
    }

    /// <summary>An accessor bound to one context. The framework's HttpContextAccessor keeps the
    /// context in a static AsyncLocal, so two of them in one test would share the last one set.</summary>
    private sealed class FixedContext(HttpContext context) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get => context; set { } }
    }

    /// <summary>A signed-in principal carrying the claims a sign-in would stamp for this account.</summary>
    private static ClaimsPrincipal SignedIn(AppUser user)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, user.DisplayName),
            new("username", user.Username),
            new(ClaimTypes.Role, user.Role),
            new(Capabilities.StampClaimType, Capabilities.Stamp),
        };
        if (user.CanRead) claims.Add(new Claim(Capabilities.ClaimType, Capabilities.Read));
        if (user.CanWrite) claims.Add(new Claim(Capabilities.ClaimType, Capabilities.Write));
        if (user.CanDelete) claims.Add(new Claim(Capabilities.ClaimType, Capabilities.Delete));
        if (user.IsMentor) claims.Add(new Claim(Capabilities.ClaimType, Capabilities.Mentor));
        return Principal(claims);
    }

    private static ClaimsPrincipal Principal(IEnumerable<Claim> claims) =>
        new(new ClaimsIdentity(claims, "test", ClaimTypes.Name, ClaimTypes.Role));

    private static AppUser Account(bool admin = false, bool read = true, bool write = false,
        bool delete = false, bool mentor = false)
    {
        var u = new AppUser { Username = "sam", DisplayName = "Sam" };
        u.SetCapabilities(admin, read, write, delete, mentor);
        return u;
    }

    // --- the stored account -----------------------------------------------------------------
    [Fact]
    public void SetCapabilities_keeps_the_role_label_in_step()
    {
        Assert.Equal("Viewer", Account(read: true).Role);
        Assert.Equal("Editor", Account(write: true).Role);
        Assert.Equal("Admin", Account(admin: true).Role);
    }

    [Fact]
    public void Admin_account_holds_every_capability()
    {
        var u = Account(admin: true, read: false, write: false, delete: false, mentor: false);

        Assert.True(u.CanRead);
        Assert.True(u.CanWrite);
        Assert.True(u.CanDelete);
        Assert.True(u.IsMentor);
    }

    [Fact]
    public void Capabilities_are_independent_of_each_other()
    {
        var mentor = Account(read: true, mentor: true);

        Assert.True(mentor.IsMentor);
        Assert.False(mentor.CanWrite);
        Assert.False(mentor.CanDelete);
        Assert.Equal("Viewer", mentor.Role);
    }

    // --- claims to capabilities -------------------------------------------------------------
    [Fact]
    public void Signed_in_user_holds_exactly_the_granted_capabilities()
    {
        var user = Ctx("Local", SignedIn(Account(read: true, write: true)));

        Assert.True(user.CanRead);
        Assert.True(user.CanWrite);
        Assert.False(user.CanDelete);
        Assert.False(user.IsMentor);
        Assert.False(user.IsAdmin);
    }

    [Fact]
    public void Delete_is_granted_on_its_own()
    {
        var user = Ctx("Local", SignedIn(Account(read: true, write: true, delete: true)));

        Assert.True(user.CanDelete);
    }

    [Fact]
    public void Mentor_grants_nothing_on_the_knowledge_base()
    {
        var user = Ctx("Local", SignedIn(Account(read: true, mentor: true)));

        Assert.True(user.IsMentor);
        Assert.False(user.CanWrite);
        Assert.False(user.CanDelete);
        Assert.False(user.IsAdmin);
    }

    [Fact]
    public void Read_can_be_withheld()
    {
        var user = Ctx("Local", SignedIn(Account(read: false)));

        Assert.True(user.IsAuthenticated);
        Assert.False(user.CanRead);
    }

    [Fact]
    public void Admin_holds_every_capability_on_the_request()
    {
        var user = Ctx("Local", SignedIn(Account(admin: true)));

        Assert.True(user.IsAdmin);
        Assert.True(user.CanRead);
        Assert.True(user.CanWrite);
        Assert.True(user.CanDelete);
        Assert.True(user.IsMentor);
    }

    [Fact]
    public void Signed_out_user_holds_nothing()
    {
        var user = Ctx("Local", new ClaimsPrincipal(new ClaimsIdentity()));

        Assert.False(user.IsAuthenticated);
        Assert.False(user.CanRead);
        Assert.False(user.CanWrite);
        Assert.False(user.CanDelete);
        Assert.False(user.IsAdmin);
    }

    // --- cookies issued before capabilities existed ------------------------------------------
    [Fact]
    public void Legacy_editor_cookie_maps_to_read_and_write()
    {
        var user = Ctx("Local", Principal(new[] { new Claim(ClaimTypes.Role, "Editor") }));

        Assert.True(user.CanRead);
        Assert.True(user.CanWrite);
        Assert.False(user.CanDelete); // Delete is a new grant an admin makes explicitly
        Assert.False(user.IsMentor);
    }

    [Fact]
    public void Legacy_viewer_cookie_maps_to_read_only()
    {
        var user = Ctx("Local", Principal(new[] { new Claim(ClaimTypes.Role, "Viewer") }));

        Assert.True(user.CanRead);
        Assert.False(user.CanWrite);
    }

    // --- the other auth modes ---------------------------------------------------------------
    [Fact]
    public void Open_mode_grants_everything()
    {
        var user = Ctx("Open", new ClaimsPrincipal(new ClaimsIdentity()));

        Assert.True(user.IsAdmin);
        Assert.True(user.CanRead);
        Assert.True(user.CanWrite);
        Assert.True(user.CanDelete);
        Assert.True(user.IsMentor);
    }

    [Fact]
    public void Windows_mode_grants_write_to_the_editor_groups_only()
    {
        var inGroup = Ctx("Windows", Principal(new[] { new Claim(ClaimTypes.Role, "KB-Editors") }), "KB-Editors");
        var outOfGroup = Ctx("Windows", Principal(new[] { new Claim(ClaimTypes.Role, "KB-Readers") }), "KB-Editors");

        Assert.True(inGroup.CanWrite);
        Assert.True(inGroup.CanDelete);
        Assert.False(inGroup.IsMentor); // no per-user store in Windows mode

        Assert.True(outOfGroup.CanRead);
        Assert.False(outOfGroup.CanWrite);
        Assert.False(outOfGroup.CanDelete);
    }

    // --- capabilities narrow the per-project list, never widen it ----------------------------
    [Fact]
    public void Listed_project_editor_without_write_cannot_edit()
    {
        var project = new Project
        {
            OwnerUsername = "alice",
            Editors = { new ProjectEditor { Username = "bob" } }
        };

        Assert.False(ProjectAccess.CanEdit(project, FakeUser.Viewer("bob")));
        Assert.True(ProjectAccess.CanEdit(project, FakeUser.Editor("bob")));
    }

    [Fact]
    public void Project_owner_without_write_cannot_edit_or_manage()
    {
        var project = new Project { OwnerUsername = "alice" };
        var alice = FakeUser.Viewer("alice");

        Assert.False(ProjectAccess.CanEdit(project, alice));
        Assert.False(ProjectAccess.CanManage(project, alice));
    }
}
