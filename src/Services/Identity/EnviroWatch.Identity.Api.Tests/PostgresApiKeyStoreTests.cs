using EnviroWatch.Identity.Api.Data;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.ApiKeys;
using EnviroWatch.Identity.Api.Domain.Security;
using EnviroWatch.Identity.Api.Tests.Infrastructure;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>API key trên SQL thật (<c>identity_test_&lt;guid&gt;</c>): chỉ có hash trong DB, giới hạn nguyên tử, thu hồi lọc theo chủ.</summary>
[Collection("postgres")]
public class PostgresApiKeyStoreTests
{
    private readonly PostgresTestDatabase _db;
    private readonly PostgresApiKeyStore _keys;
    private readonly PostgresUserStore _users;

    public PostgresApiKeyStoreTests(PostgresTestDatabase db)
    {
        _db = db;
        _keys = new PostgresApiKeyStore(db.DataSource);
        _users = new PostgresUserStore(db.DataSource);
    }

    private async Task<Guid> UserAsync()
    {
        var user = new UserAccount(Guid.NewGuid(), TestData.UniqueEmail("key"), "Key User", "$2a$10$notarealhashnotarealhashnotarealhashnotarealhashxx",
            Roles.Developer, AccountStatus.Active, 0, 1, TestData.Now, TestData.Now, null, null, null);
        Assert.True(await _users.TryCreateAsync(user, default));
        return user.Id;
    }

    private static (ApiKey Key, string Full, string Secret) NewKey(Guid userId)
    {
        var (full, keyId, secret) = ApiKeyFormat.Create(new RandomSecretGenerator());
        return (new ApiKey(Guid.NewGuid(), userId, keyId, ApiKeyFormat.HashSecret(secret), "k", [ApiKey.ReadScope], TestData.Now, null, null), full, secret);
    }

    [Fact]
    public async Task Row_contains_only_the_hash_and_round_trips()
    {
        var user = await UserAsync();
        var (key, full, secret) = NewKey(user);
        Assert.True(await _keys.TryCreateAsync(key, 5, default));

        await using var cmd = _db.DataSource.CreateCommand("SELECT to_jsonb(k)::text || encode(k.secret_hash, 'hex') FROM api_keys k WHERE id = @id");
        cmd.Parameters.AddWithValue("id", key.Id);
        var row = (string)(await cmd.ExecuteScalarAsync())!;
        Assert.DoesNotContain(full, row);
        Assert.DoesNotContain(secret, row);
        Assert.Contains(Convert.ToHexString(ApiKeyFormat.HashSecret(secret)), row, StringComparison.OrdinalIgnoreCase);

        var found = await _keys.FindByKeyIdAsync(key.KeyId, default);
        Assert.Equal(key.SecretHash, found!.SecretHash);
        Assert.Equal(["read"], found.Scopes);
    }

    [Fact]
    public async Task Eight_concurrent_creations_respect_the_limit_of_five()
    {
        var user = await UserAsync();
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => _keys.TryCreateAsync(NewKey(user).Key, 5, default)));
        Assert.Equal(5, results.Count(r => r));
        Assert.Equal(5, await _db.ScalarAsync("SELECT count(*) FROM api_keys WHERE user_id = @u", ("u", user)));
    }

    [Fact]
    public async Task Revoke_is_scoped_to_the_owner_and_keeps_the_first_timestamp()
    {
        var a = await UserAsync();
        var b = await UserAsync();
        var (key, _, _) = NewKey(a);
        await _keys.TryCreateAsync(key, 5, default);

        Assert.False(await _keys.RevokeAsync(b, key.Id, TestData.Now, default));
        Assert.Null((await _keys.FindByKeyIdAsync(key.KeyId, default))!.RevokedAt);
        Assert.Empty(await _keys.ListAsync(b, default));

        Assert.True(await _keys.RevokeAsync(a, key.Id, TestData.Now, default));
        Assert.True(await _keys.RevokeAsync(a, key.Id, TestData.Now.AddHours(1), default));
        Assert.Equal(TestData.Now, (await _keys.FindByKeyIdAsync(key.KeyId, default))!.RevokedAt);
    }

    [Fact]
    public async Task Bootstrapper_created_the_api_keys_table()
    {
        Assert.Equal(1, await _db.ScalarAsync("SELECT count(*) FROM information_schema.tables WHERE table_name = 'api_keys'"));
    }
}
