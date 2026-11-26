using ITKnowledgeBase.Models;

namespace Tests;

public class DraftVisibilityTests
{
    private static TestDb Seed()
    {
        var t = new TestDb(FakeUser.Admin("seed"));
        t.Db.Solutions.AddRange(
            new Solution { Title = "Pub", Category = "X", IsPublished = true, UpdatedBy = "Alice" },
            new Solution { Title = "AliceDraft", Category = "X", IsPublished = false, UpdatedBy = "Alice" },
            new Solution { Title = "BobDraft", Category = "X", IsPublished = false, UpdatedBy = "Bob" });
        t.Db.SaveChanges();
        return t;
    }

    [Fact]
    public void Editor_sees_published_and_only_their_own_draft()
    {
        using var t = Seed();
        using var db = t.As(new FakeUser { Name = "Alice", Username = "alice", CanWrite = true });
        var titles = db.Solutions.Select(s => s.Title).ToList();
        Assert.Contains("Pub", titles);
        Assert.Contains("AliceDraft", titles);
        Assert.DoesNotContain("BobDraft", titles);
    }

    [Fact]
    public void A_different_editor_does_not_see_someone_elses_draft()
    {
        using var t = Seed();
        using var db = t.As(new FakeUser { Name = "Bob", Username = "bob", CanWrite = true });
        var titles = db.Solutions.Select(s => s.Title).ToList();
        Assert.Contains("BobDraft", titles);
        Assert.DoesNotContain("AliceDraft", titles);
    }

    [Fact]
    public void Admin_sees_all_drafts()
    {
        using var t = Seed();
        using var db = t.As(FakeUser.Admin("dan"));
        Assert.Equal(3, db.Solutions.Count());
    }

    [Fact]
    public void Viewer_sees_only_published()
    {
        using var t = Seed();
        using var db = t.As(FakeUser.Viewer("eve"));
        var titles = db.Solutions.Select(s => s.Title).ToList();
        Assert.Single(titles);
        Assert.Equal("Pub", titles[0]);
    }
}
