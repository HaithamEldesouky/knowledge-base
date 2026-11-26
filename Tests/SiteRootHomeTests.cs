using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Tests;

/// <summary>The site root sends a Read-less user to their own home. Opening <c>/</c> signed out
/// signs in through <c>?ReturnUrl=/</c>, and Login follows it, so before this a mentor or a paired
/// newcomer without Read landed on Access denied after a bookmark or an expired session — the
/// v2.3 retest of #330 found it. The Read gate now asks <see cref="HomePage.RefusedRedirectAsync"/>.</summary>
public class SiteRootHomeTests
{
    private static FakeUser ReadLess(string name, bool mentor = false) =>
        new() { Name = name, Username = name, CanRead = false, CanWrite = false, CanDelete = false, IsMentor = mentor };

    private static async Task PairAsync(TestDb t, string newcomer)
    {
        t.Db.MentorAssignments.Add(new MentorAssignment { NewcomerUsername = newcomer, MentorUsername = "mia" });
        await t.Db.SaveChangesAsync();
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/Index")]
    [InlineData("/index")]
    public async Task Site_root_sends_a_read_less_mentor_to_my_newcomers(string path)
    {
        using var t = new TestDb(FakeUser.Admin("admin"));

        var target = await new HomePage(t.Db).RefusedRedirectAsync(path, ReadLess("mia", mentor: true));

        Assert.Equal("/GetStarted/Mentees", target);
    }

    [Fact]
    public async Task Site_root_sends_a_read_less_paired_newcomer_to_their_checklist()
    {
        using var t = new TestDb(FakeUser.Admin("admin"));
        await PairAsync(t, "nina");

        var target = await new HomePage(t.Db).RefusedRedirectAsync("/", ReadLess("nina"));

        Assert.Equal(HomePage.NewcomerChecklist, target);
    }

    [Fact]
    public async Task Site_root_sends_a_user_with_no_home_to_access_denied()
    {
        using var t = new TestDb(FakeUser.Admin("admin"));

        var target = await new HomePage(t.Db).RefusedRedirectAsync("/", ReadLess("orphan"));

        Assert.Equal("/AccessDenied", target);
    }

    [Theory]
    [InlineData("/Solutions")]
    [InlineData("/Solutions/Details/3")]
    [InlineData("/Lists")]
    [InlineData("/Search")]
    public async Task A_page_they_cannot_open_still_goes_to_access_denied(string path)
    {
        using var t = new TestDb(FakeUser.Admin("admin"));
        await PairAsync(t, "nina");

        var mentor = await new HomePage(t.Db).RefusedRedirectAsync(path, ReadLess("mia", mentor: true));
        var newcomer = await new HomePage(t.Db).RefusedRedirectAsync(path, ReadLess("nina"));

        Assert.Equal("/AccessDenied", mentor);
        Assert.Equal("/AccessDenied", newcomer);
    }

    [Fact]
    public void The_read_gate_still_refuses_the_site_root_to_a_read_less_user()
    {
        // The redirect above only runs for a refused request; the root itself stays behind Read.
        Assert.True(ReadGate.Refuses(new PathString("/"), ReadLess("mia", mentor: true)));
        Assert.False(ReadGate.Refuses(new PathString("/"), new FakeUser { Username = "reader" }));
    }
}
