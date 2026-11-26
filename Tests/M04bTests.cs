using ITKnowledgeBase.Data;
using ITKnowledgeBase.Endpoints;
using ITKnowledgeBase.Models;
using Microsoft.EntityFrameworkCore;

namespace Tests;

/// <summary>
/// M04b: API keys are stored as a hash, never in plain text. The startup backfill hashes keys
/// written by earlier versions (and the legacy AppSetting.ApiKey), and the v1 auth matches the
/// X-Api-Key header against the stored hash.
/// </summary>
public class M04bTests
{
    private const string Secret = "0123456789abcdef0123456789abcdef0123456789abcdef";

    [Fact]
    public void Backfill_replaces_plain_text_key_with_its_hash()
    {
        using var t = new TestDb(FakeUser.Admin("Admin"));
        t.Db.ApiKeys.Add(new ApiKey { Name = "Old tool", Key = Secret });
        t.Db.SaveChanges();

        StartupBackfills.BackfillApiKeys(t.Db);

        var stored = t.As(FakeUser.Admin("Admin")).ApiKeys.Single();
        Assert.Equal(string.Empty, stored.Key);
        Assert.Equal(ApiKey.Hash(Secret), stored.KeyHash);
        Assert.NotEqual(Secret, stored.KeyHash);
    }

    [Fact]
    public void Backfill_moves_legacy_setting_key_hashed_and_clears_it()
    {
        using var t = new TestDb(FakeUser.Admin("Admin"));
        t.Db.Settings.Add(new AppSetting { Id = 1, ApiKey = Secret });
        t.Db.SaveChanges();

        StartupBackfills.BackfillApiKeys(t.Db);

        var db = t.As(FakeUser.Admin("Admin"));
        var stored = db.ApiKeys.Single();
        Assert.Equal(string.Empty, stored.Key);
        Assert.Equal(ApiKey.Hash(Secret), stored.KeyHash);
        Assert.Null(db.Settings.Find(1)!.ApiKey);
    }

    [Fact]
    public void Backfill_is_idempotent_on_hashed_keys()
    {
        using var t = new TestDb(FakeUser.Admin("Admin"));
        t.Db.ApiKeys.Add(new ApiKey { Name = "Old tool", Key = Secret });
        t.Db.SaveChanges();

        StartupBackfills.BackfillApiKeys(t.Db);
        StartupBackfills.BackfillApiKeys(t.Db);

        Assert.Equal(ApiKey.Hash(Secret), t.As(FakeUser.Admin("Admin")).ApiKeys.Single().KeyHash);
    }

    [Fact]
    public void Migrations_cover_the_key_hash_column()
    {
        using var t = new TestDb(FakeUser.Admin("Admin"));

        var pending = t.Db.Database.HasPendingModelChanges();

        Assert.False(pending);
    }

    [Fact]
    public void FindKey_matches_the_secret_not_the_stored_hash()
    {
        var keys = new[] { new ApiKey { Name = "Tool", KeyHash = ApiKey.Hash(Secret) } };

        var bySecret = ApiV1Endpoints.FindKey(keys, Secret);
        var byHash = ApiV1Endpoints.FindKey(keys, ApiKey.Hash(Secret));
        var byWrong = ApiV1Endpoints.FindKey(keys, "wrong");

        Assert.Same(keys[0], bySecret);
        Assert.Null(byHash);
        Assert.Null(byWrong);
    }
}
