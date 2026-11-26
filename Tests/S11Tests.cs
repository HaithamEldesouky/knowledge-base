using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages;
using ITKnowledgeBase.Services;
using Xunit;

namespace Tests;

/// <summary>#297: since #295 let a Read-less newcomer paired with a mentor reach their own
/// checklist through the Read gate, /AccessDenied's Newcomer link must agree — it was mentor-only
/// before this, so a paired newcomer landing here had no way back to /GetStarted.</summary>
public class S11Tests
{
    [Fact]
    public async Task A_paired_newcomer_without_read_gets_the_newcomer_link()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        t.Db.MentorAssignments.Add(new MentorAssignment { NewcomerUsername = "nina", MentorUsername = "mia" });
        await t.Db.SaveChangesAsync();
        var nina = FakeUser.Viewer("nina");
        nina.CanRead = false;
        var model = new AccessDeniedModel(nina, new HomePage(t.Db));

        await model.OnGetAsync(CancellationToken.None);

        Assert.False(model.CanRead);
        Assert.True(model.ShowNewcomerLink);
    }

    [Fact]
    public async Task A_user_no_mentor_tracks_still_gets_no_newcomer_link()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        t.Db.MentorAssignments.Add(new MentorAssignment { NewcomerUsername = "nina", MentorUsername = "mia" });
        await t.Db.SaveChangesAsync();
        var vic = FakeUser.Viewer("vic");
        vic.CanRead = false;
        var model = new AccessDeniedModel(vic, new HomePage(t.Db));

        await model.OnGetAsync(CancellationToken.None);

        Assert.False(model.CanRead);
        Assert.False(model.ShowNewcomerLink);
    }

    [Fact]
    public async Task An_unauthenticated_visitor_gets_no_newcomer_link()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        t.Db.MentorAssignments.Add(new MentorAssignment { NewcomerUsername = "nina", MentorUsername = "mia" });
        await t.Db.SaveChangesAsync();
        var anon = FakeUser.Viewer("nina");
        anon.CanRead = false;
        anon.IsAuthenticated = false;
        var model = new AccessDeniedModel(anon, new HomePage(t.Db));

        await model.OnGetAsync(CancellationToken.None);

        Assert.False(model.ShowNewcomerLink);
    }
}
