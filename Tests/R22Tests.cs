using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Xunit;

namespace Tests;

/// <summary>#258: the home page needs Read, so a signed-in user without it must not be sent there
/// after login — that just bounces them to /AccessDenied. A mentor lands on My newcomers, a paired
/// newcomer on their own checklist. A user with Read is unaffected. #330 moved the rule out of
/// LoginModel.LandingPage into Services/HomePage.cs, which also tells apart a paired newcomer from
/// an unpaired one (see V04Tests).</summary>
public class R22Tests
{
    [Fact]
    public async Task No_read_mentor_lands_on_mentees()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));

        var page = await new HomePage(t.Db).HomeForAsync("mia", canRead: false, isMentor: true);

        Assert.Equal("/GetStarted/Mentees", page);
    }

    [Fact]
    public async Task No_read_non_mentor_lands_on_the_newcomer_checklist()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        t.Db.MentorAssignments.Add(new MentorAssignment { NewcomerUsername = "nina", MentorUsername = "mia" });
        await t.Db.SaveChangesAsync();

        var page = await new HomePage(t.Db).HomeForAsync("nina", canRead: false, isMentor: false);

        Assert.Equal("/GetStarted/Index", page);
    }

    [Fact]
    public async Task Read_user_lands_on_the_home_page_regardless_of_mentor_status()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        var home = new HomePage(t.Db);

        Assert.Equal("/Index", await home.HomeForAsync("vic", canRead: true, isMentor: false));
        Assert.Equal("/Index", await home.HomeForAsync("mia", canRead: true, isMentor: true));
    }
}
