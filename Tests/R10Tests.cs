using ITKnowledgeBase.Models;
using ITKnowledgeBase.Services;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>R10: when every card names a non-admin Approver, an admin must still reach
/// /Approvals to break a change stuck on its own submitter (the named Approver submitted it
/// themselves), but stays locked out of a card they merely don't approve.</summary>
public class R10Tests
{
    private static AppUser Account(string username, string role = "Editor") =>
        new() { Username = username, DisplayName = username, PasswordHash = "x", Role = role, CanRead = true, CanWrite = true };

    /// <summary>Names "nora" as the Approver of every card, so the admin decides none of them.</summary>
    private static async Task NameEveryCardAsync(TestDb t, FakeUser admin)
    {
        var approvals = new TestServices(t.Db, admin).Approvals;
        foreach (var card in ContentTypes.All)
            await approvals.SetApproverAsync(card, "nora");
    }

    [Fact]
    public async Task Admin_regains_the_queue_entry_when_a_change_is_stuck_on_its_submitter()
    {
        var admin = FakeUser.Admin("Root");
        var nora = FakeUser.Editor("Nora");
        using var t = new TestDb(admin);
        t.Db.Users.AddRange(Account("root", "Admin"), Account("nora"));
        await t.Db.SaveChangesAsync();
        // Nora submits the change as an ordinary editor, then is named the card's Approver
        // afterwards — the stuck-on-submitter case (she can't approve her own change).
        await new TestServices(t.As(nora), nora).Content.CreateAsync("Solution", new Solution { Title = "Sol", Category = "Net" }, null);
        await NameEveryCardAsync(t, admin);

        using var adminDb = t.As(admin);
        var approvals = new TestServices(adminDb, admin).Approvals;

        Assert.True(await approvals.IsApproverAsync());
    }

    [Fact]
    public async Task Admin_stays_locked_out_when_no_change_is_stuck()
    {
        var admin = FakeUser.Admin("Root");
        var eve = FakeUser.Editor("Eve");
        using var t = new TestDb(admin);
        t.Db.Users.AddRange(Account("root", "Admin"), Account("nora"), Account("eve"));
        await t.Db.SaveChangesAsync();
        // Every card names a non-admin Approver, but this change was submitted by someone else.
        await NameEveryCardAsync(t, admin);
        await new TestServices(t.As(eve), eve).Content.CreateAsync("Solution", new Solution { Title = "Sol", Category = "Net" }, null);

        using var adminDb = t.As(admin);
        var approvals = new TestServices(adminDb, admin).Approvals;

        Assert.False(await approvals.IsApproverAsync());
    }
}
