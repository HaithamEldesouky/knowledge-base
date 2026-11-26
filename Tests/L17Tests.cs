using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Xunit;

namespace Tests;

/// <summary>L17: <c>?newcomer=</c> is matched to a real account ignoring case and resolved to the
/// stored username, so ticks land on the key progress is counted by; an unknown name is refused.</summary>
public class L17Tests
{
    private static async Task SeedAsync(TestDb t)
    {
        t.Db.Users.AddRange(
            new AppUser { Username = "mia", DisplayName = "Mia Mentor", PasswordHash = "x", IsMentor = true },
            new AppUser { Username = "ned", DisplayName = "Ned Newcomer", PasswordHash = "x" });
        await t.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task ResolveTarget_returns_stored_username_for_other_case()
    {
        using var t = new TestDb(FakeUser.Admin("Admin"));
        await SeedAsync(t);
        var kit = new TestRoadmap(t.Db, FakeUser.Admin("Admin"));

        var target = await kit.Mentors.ResolveTargetAsync("NED");

        Assert.Equal(new RoadmapTarget("ned", false), target);
    }

    [Fact]
    public async Task ResolveTarget_denies_unknown_user_even_for_admin()
    {
        using var t = new TestDb(FakeUser.Admin("Admin"));
        await SeedAsync(t);
        var kit = new TestRoadmap(t.Db, FakeUser.Admin("Admin"));

        var target = await kit.Mentors.ResolveTargetAsync("ghost");

        Assert.True(target.Denied);
        Assert.Null(target.Username);
    }

    [Fact]
    public async Task ResolveTailorTarget_returns_stored_username_and_denies_unknown()
    {
        using var t = new TestDb(FakeUser.Admin("Admin"));
        await SeedAsync(t);
        var kit = new TestRoadmap(t.Db, FakeUser.Admin("Admin"));

        var known = await kit.Mentors.ResolveTailorTargetAsync("Ned");
        var unknown = await kit.Mentors.ResolveTailorTargetAsync("ghost");

        Assert.Equal(new RoadmapTarget("ned", false), known);
        Assert.True(unknown.Denied);
    }

    [Fact]
    public async Task ResolveTarget_lets_mentor_reach_own_newcomer_in_other_case()
    {
        using var t = new TestDb(FakeUser.Admin("Admin"));
        await SeedAsync(t);
        await new TestRoadmap(t.Db, FakeUser.Admin("Admin")).Mentors.AssignAsync("ned", "mia");
        var mia = FakeUser.Editor("Mia");
        mia.IsMentor = true;
        using var db = t.As(mia);
        var kit = new TestRoadmap(db, mia);

        var target = await kit.Mentors.ResolveTargetAsync("Ned");

        Assert.Equal(new RoadmapTarget("ned", false), target);
    }
}
