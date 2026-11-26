using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;

namespace Tests;

/// <summary>L04b: the v1 API refuses an owner who cannot write, as the UI's owner picker does.</summary>
public class L04bTests
{
    private static AppUser Account(string username, bool canWrite) =>
        new() { Username = username, DisplayName = username, PasswordHash = "x", Role = "Editor", CanWrite = canWrite };

    [Fact]
    public async Task CheckOwner_refuses_a_read_only_user_but_accepts_a_writer_and_NA()
    {
        using var t = new TestDb(FakeUser.Admin("Root"));
        t.Db.Users.AddRange(Account("writer", true), Account("reader", false));
        await t.Db.SaveChangesAsync();

        Assert.NotNull(await ApiV1Endpoints.CheckOwnerAsync(t.Db, "reader", default));
        Assert.Null(await ApiV1Endpoints.CheckOwnerAsync(t.Db, "writer", default));
        Assert.Null(await ApiV1Endpoints.CheckOwnerAsync(t.Db, "N/A", default));
    }
}
