using ITKnowledgeBase.Pages;
using ITKnowledgeBase.Services;
using Xunit;

namespace Tests;

/// <summary>#245: without Read, /AccessDenied must not offer a "Back to home" that loops straight
/// back here — it should offer Sign out instead, plus a Newcomer link for a mentor (the only
/// Read-less user the Read gate still lets reach /GetStarted). #297 extends the link to a paired
/// newcomer too; see S11Tests.</summary>
public class R06Tests
{
    [Fact]
    public async Task CanRead_user_gets_the_normal_back_to_home_button()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        var model = new AccessDeniedModel(FakeUser.Viewer("vic"), new HomePage(t.Db));

        await model.OnGetAsync(CancellationToken.None);

        Assert.True(model.CanRead);
    }

    [Fact]
    public async Task No_read_non_mentor_gets_no_newcomer_link()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        var user = FakeUser.Viewer("nina");
        user.CanRead = false;
        var model = new AccessDeniedModel(user, new HomePage(t.Db));

        await model.OnGetAsync(CancellationToken.None);

        Assert.False(model.CanRead);
        Assert.False(model.ShowNewcomerLink);
    }

    [Fact]
    public async Task No_read_mentor_gets_a_newcomer_link()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        var user = FakeUser.Viewer("mia");
        user.CanRead = false;
        user.IsMentor = true;
        var model = new AccessDeniedModel(user, new HomePage(t.Db));

        await model.OnGetAsync(CancellationToken.None);

        Assert.False(model.CanRead);
        Assert.True(model.ShowNewcomerLink);
    }
}
