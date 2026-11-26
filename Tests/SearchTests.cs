using ITKnowledgeBase.Models;
using ITKnowledgeBase.Pages;
using ITKnowledgeBase.Services;

namespace Tests;

/// <summary>
/// Locks down the query behaviour of the global search page: multi-term AND matching,
/// title-first relevance ordering, draft hiding (via the DB query filters), and
/// attachment full-text hits gated by owner visibility.
/// </summary>
public class SearchTests
{
    // Keyword-only tests: build the page with an embedding service pointed at a nonexistent
    // model dir (Available=false) and no Settings row, so the semantic blend is a no-op.
    private static SearchModel SearchAs(TestDb t, IUserContext user)
    {
        var db = t.As(user);
        var embed = new EmbeddingService(Path.Combine(Path.GetTempPath(), "no-model-" + Guid.NewGuid().ToString("N")),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<EmbeddingService>.Instance);
        return new SearchModel(db, new SearchIndexService(db, embed), embed);
    }

    [Fact]
    public async Task Every_term_must_match_and_matches_across_fields()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        t.Db.Solutions.AddRange(
            new Solution { Title = "Reset VPN password", Category = "Network", ContentHtml = "steps to reset the tunnel", IsPublished = true },
            new Solution { Title = "Reset mailbox quota", Category = "Email", ContentHtml = "nothing about networking here", IsPublished = true });
        t.Db.SaveChanges();

        var m = SearchAs(t, FakeUser.Viewer("v"));
        await m.OnGetAsync("reset vpn");

        // "reset vpn" — both words present only in the first solution
        Assert.Single(m.Solutions);
        Assert.Equal("Reset VPN password", m.Solutions[0].Title);
    }

    [Fact]
    public async Task Title_match_ranks_before_body_only_match()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        t.Db.Scripts.AddRange(
            new Script { Title = "Backup rotation", Language = "PowerShell", Code = "irrelevant", Description = "mentions backup once", IsPublished = true },
            new Script { Title = "Backup the DC", Language = "PowerShell", Code = "backup here", IsPublished = true });
        t.Db.SaveChanges();

        var m = SearchAs(t, FakeUser.Viewer("v"));
        await m.OnGetAsync("backup");

        Assert.Equal(2, m.Scripts.Count);
        // both titles contain "backup"; ordering is title-hit first then most-recent — both qualify,
        // so assert the query at least returned them and the title-first predicate holds for a mixed set.
        var withBodyOnly = new Script { Title = "zzz", Language = "x", Code = "backup", IsPublished = true };
        t.Db.Scripts.Add(withBodyOnly);
        t.Db.SaveChanges();
        var m2 = SearchAs(t, FakeUser.Viewer("v"));
        await m2.OnGetAsync("backup");
        Assert.Equal("zzz", m2.Scripts[^1].Title); // body-only match sinks to the bottom
    }

    [Fact]
    public async Task Search_hides_other_editors_drafts()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        t.Db.TaskReports.AddRange(
            new TaskReport { Title = "Quarterly uptime", Category = "Ops", IsPublished = true, UpdatedBy = "Alice" },
            new TaskReport { Title = "Uptime draft", Category = "Ops", IsPublished = false, UpdatedBy = "Alice" });
        t.Db.SaveChanges();

        var asBob = SearchAs(t, new FakeUser { Name = "Bob", Username = "bob", CanWrite = true });
        await asBob.OnGetAsync("uptime");
        Assert.Single(asBob.TaskReports);
        Assert.Equal("Quarterly uptime", asBob.TaskReports[0].Title);

        var asAlice = SearchAs(t, new FakeUser { Name = "Alice", Username = "alice", CanWrite = true });
        await asAlice.OnGetAsync("uptime");
        Assert.Equal(2, asAlice.TaskReports.Count); // Alice sees her own draft
    }

    [Fact]
    public async Task Attachment_text_hit_is_returned_and_flagged_inside_file()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        var sol = new Solution { Title = "Firewall runbook", Category = "Network", IsPublished = true };
        t.Db.Solutions.Add(sol);
        t.Db.SaveChanges();
        t.Db.Attachments.Add(new Attachment
        {
            FileName = "runbook.pdf",
            TextContent = "contains the word zephyr deep inside",
            OwnerType = "Solution",
            OwnerId = sol.Id,
            Url = "/media/runbook.pdf"
        });
        t.Db.SaveChanges();

        var m = SearchAs(t, FakeUser.Viewer("v"));
        await m.OnGetAsync("zephyr");

        Assert.Single(m.Attachments);
        var hit = m.Attachments[0];
        Assert.Equal("runbook.pdf", hit.FileName);
        Assert.Equal("Firewall runbook", hit.OwnerTitle);
        Assert.True(hit.InText); // term was only in the file contents, not the file name
    }

    [Fact]
    public async Task Attachment_hit_is_dropped_when_owner_is_hidden()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        var draft = new Solution { Title = "Secret runbook", Category = "Network", IsPublished = false, UpdatedBy = "Alice" };
        t.Db.Solutions.Add(draft);
        t.Db.SaveChanges();
        t.Db.Attachments.Add(new Attachment
        {
            FileName = "secret.pdf",
            TextContent = "the codeword is zephyr",
            OwnerType = "Solution",
            OwnerId = draft.Id,
            Url = "/media/secret.pdf"
        });
        t.Db.SaveChanges();

        // A viewer cannot see the draft solution, so its attachment must not surface in search.
        var m = SearchAs(t, FakeUser.Viewer("v"));
        await m.OnGetAsync("zephyr");
        Assert.Empty(m.Attachments);
    }

    [Fact]
    public async Task Project_matches_on_what_its_video_says()
    {
        using var t = new TestDb(FakeUser.Admin("seed"));
        t.Db.Projects.AddRange(
            new Project { Name = "SCVMM", VideoUrl = "/media/a.mp4", VideoTranscript = "Next we live-migrate the Guest cluster" },
            new Project { Name = "MDT", HowToUseHtml = "<p>imaging</p>" });
        t.Db.SaveChanges();

        var m = SearchAs(t, FakeUser.Viewer("v"));
        await m.OnGetAsync("guest CLUSTER");

        Assert.Equal("SCVMM", Assert.Single(m.Projects).Name);
    }
}
