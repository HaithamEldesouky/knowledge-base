using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Tests;

/// <summary>Ticket #341: no user type sees a header entry that sends them to Access denied. The
/// repo has no Razor-rendering harness, so the layout's conditions are pinned from its source, and
/// the Read gate and home rule those conditions follow are checked directly.</summary>
public class W02Tests
{
    private static FakeUser User(string name, bool read, bool write = false, bool mentor = false, bool admin = false) =>
        new() { Name = name, Username = name, CanRead = read, CanWrite = write, CanDelete = write, IsMentor = mentor, IsAdmin = admin };

    public static TheoryData<string, bool, bool, bool, bool, bool> Cases => new()
    {
        // name, read, write, mentor, admin, paired
        { "admin", true, true, true, true, false },
        { "reader", true, false, false, false, false },
        { "mia", false, false, true, false, false },          // Read-less mentor
        { "nina", false, false, false, false, true },         // Read-less paired newcomer
        { "orphan", false, false, false, false, false },      // Read-less, unpaired, not a mentor
        { "wally", false, true, false, false, false },        // Write-only
        { "mentor", true, false, true, false, false },        // mentor with Read
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_logo_never_leads_to_the_read_gate(string name, bool read, bool write,
        bool mentor, bool admin, bool paired)
    {
        using var t = new TestDb(FakeUser.Admin("root"));
        if (paired)
        {
            t.Db.MentorAssignments.Add(new MentorAssignment { NewcomerUsername = name, MentorUsername = "mia" });
            await t.Db.SaveChangesAsync();
        }
        var u = User(name, read, write, mentor, admin);

        var home = await new HomePage(t.Db).HomeForAsync(u);

        if (home is not null)
            Assert.False(await ReadGate.RefusesAsync(new PathString(home), u, t.Db), $"{name}: the logo hits the Read gate");
    }

    [Fact]
    public async Task The_read_gate_backs_the_layouts_conditions()
    {
        using var t = new TestDb(FakeUser.Admin("root"));
        t.Db.MentorAssignments.Add(new MentorAssignment { NewcomerUsername = "nina", MentorUsername = "mia" });
        await t.Db.SaveChangesAsync();
        var writeOnly = User("wanda", read: false, write: true);
        var mentor = User("mia", read: false, mentor: true);
        var newcomer = User("nina", read: false);
        var orphan = User("orphan", read: false);

        // Search, the sections, Approvals and Audit sit behind Read, whatever else the user holds.
        foreach (var path in new[] { "/Search", "/Solutions", "/Lists", "/Approvals", "/Audit" })
            Assert.True(await ReadGate.RefusesAsync(new PathString(path), writeOnly, t.Db), path);
        // The bell (ShowBell) opens to a Read-less mentor, not to a paired newcomer.
        Assert.False(await ReadGate.RefusesAsync(new PathString("/Notifications"), mentor, t.Db));
        Assert.True(await ReadGate.RefusesAsync(new PathString("/Notifications"), newcomer, t.Db));
        // Newcomer (ShowMenu) opens to a Read-less mentor and a paired newcomer, not to anyone else.
        Assert.False(await ReadGate.RefusesAsync(new PathString("/GetStarted/Index"), mentor, t.Db));
        Assert.False(await ReadGate.RefusesAsync(new PathString("/GetStarted/Index"), newcomer, t.Db));
        Assert.True(await ReadGate.RefusesAsync(new PathString("/GetStarted/Index"), orphan, t.Db));
        Assert.True(await ReadGate.RefusesAsync(new PathString("/GetStarted/Index"), writeOnly, t.Db));
    }

    [Fact]
    public void Layout_gates_each_entry_on_what_its_page_needs()
    {
        var src = RepoFile.Read("Pages", "Shared", "_Layout.cshtml");

        Assert.Contains("var ShowMenu = CurrentUser.CanRead || CurrentUser.IsMentor || IsPairedNewcomer;", src);
        Assert.Contains("var ShowBell = CurrentUser.CanRead || CurrentUser.IsMentor;", src);
        AssertGuardedBy(src, "asp-page=\"/Search\"", "@if (CurrentUser.CanRead)");
        AssertGuardedBy(src, "class=\"dropdown kb-nav", "@if (ShowMenu)");
        AssertGuardedBy(src, "Component.InvokeAsync(\"Notifications\")", "@if (ShowBell)");
        AssertGuardedBy(src, "asp-page=\"/Approvals/Index\"", "@if (IsApprover)");
        AssertGuardedBy(src, "@if (IsApprover)", "@if (CurrentUser.CanRead)");
        AssertGuardedBy(src, "asp-page=\"/Audit/Index\"", "@if (CurrentUser.CanWrite)");
        // Approvals and Audit share one Read check: Audit's CanWrite check sits in the same block.
        Assert.Matches(@"@if \(CurrentUser\.CanRead\)\s*\{\s*@if \(IsApprover\)[\s\S]*?@if \(CurrentUser\.CanWrite\)\s*\{\s*<li><a class=""dropdown-item"" asp-page=""/Audit/Index""", src);
    }

    // The nearest @if before the marker is the expected condition.
    private static void AssertGuardedBy(string src, string marker, string condition)
    {
        var at = src.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(at >= 0, $"{marker} not found");
        var ifAt = src.LastIndexOf("@if", at, StringComparison.Ordinal);
        Assert.True(ifAt >= 0, $"no @if before {marker}");
        Assert.StartsWith(condition, src[ifAt..]);
    }

    [Fact]
    public async Task A_write_only_user_cannot_be_named_a_cards_approver()
    {
        var admin = FakeUser.Admin("root");
        using var t = new TestDb(admin);
        t.Db.Users.Add(new AppUser { Username = "wanda", DisplayName = "wanda", PasswordHash = "x", Role = "Editor", CanRead = false, CanWrite = true });
        t.Db.Users.Add(new AppUser { Username = "ed", DisplayName = "ed", PasswordHash = "x", Role = "Editor", CanRead = true, CanWrite = true });
        await t.Db.SaveChangesAsync();
        var approvals = new TestServices(t.Db, admin).Approvals;

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => approvals.SetApproverAsync("Solution", "wanda"));
        await approvals.SetApproverAsync("Script", "ed");

        Assert.Contains("can't read", ex.Message);
        Assert.Null(await approvals.ApproverOfAsync("Solution"));
        Assert.Equal("ed", await approvals.ApproverOfAsync("Script"));
    }

    [Fact]
    public void Access_denied_does_not_tell_an_admin_that_editing_is_restricted()
    {
        using var t = new TestDb(FakeUser.Admin("root"));
        var src = RepoFile.Read("Pages", "AccessDenied.cshtml");

        var admin = new AccessDeniedModel(FakeUser.Admin("root"), new HomePage(t.Db));
        var viewer = new AccessDeniedModel(FakeUser.Viewer("vic"), new HomePage(t.Db));

        Assert.True(admin.CanWrite);
        Assert.False(viewer.CanWrite);
        var restricted = src.IndexOf("You have view access, but editing is restricted", StringComparison.Ordinal);
        Assert.True(restricted > src.IndexOf("@if (Model.CanWrite)", StringComparison.Ordinal));
        Assert.Contains("else", src[src.IndexOf("@if (Model.CanWrite)", StringComparison.Ordinal)..restricted]);
    }
}
