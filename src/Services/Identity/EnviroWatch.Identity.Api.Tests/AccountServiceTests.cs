using EnviroWatch.Identity.Api.Domain;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.InMemory;
using EnviroWatch.Identity.Api.Domain.Security;
using EnviroWatch.Identity.Api.Hosting.Security;
using EnviroWatch.Identity.Api.Tests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>AccountService trên store in-memory, BCrypt thật (cost 10), đồng hồ điều khiển.</summary>
public class AccountServiceTests
{
    private readonly InMemoryIdentityStore _store = new();
    private readonly ManualTimeProvider _time = new(TestData.Now);
    private readonly CountingHasher _hasher;
    private readonly AccountService _accounts;

    public AccountServiceTests()
    {
        var options = Options.Create(new IdentityServiceOptions { Password = new PasswordOptions { WorkFactor = 10 } });
        _hasher = new CountingHasher(new BCryptPasswordHasher(options));
        var jwt = Options.Create(new JwtOptions { Issuer = "envirowatch", Audience = "envirowatch-clients", SigningKey = TestData.NewSigningKey() });
        _accounts = new AccountService(
            _store, _store, _store, _hasher, new JwtTokenIssuer(JwtSigningKey.From(jwt), jwt), new RandomSecretGenerator(),
            options, _time, NullLogger<AccountService>.Instance);
    }

    private async Task<UserAccount> RegisterAsync(string email)
    {
        var result = await _accounts.RegisterAsync(email, TestData.Password, "Tester", default);
        Assert.True(result.Ok);
        return result.Value!;
    }

    [Fact]
    public async Task Unknown_email_and_wrong_password_each_cost_exactly_one_verify()
    {
        await RegisterAsync("known@x.test");
        _hasher.Reset();

        var unknown = await _accounts.LoginAsync("nobody@x.test", TestData.Password, default);
        Assert.Equal(1, _hasher.Verifies);
        Assert.Equal(1, _hasher.VerifiesWithoutHash);

        var wrong = await _accounts.LoginAsync("known@x.test", TestData.OtherPassword, default);
        Assert.Equal(2, _hasher.Verifies);
        Assert.Equal(1, _hasher.VerifiesWithoutHash);

        var garbage = await _accounts.LoginAsync("not an email", "\u0000", default);
        Assert.Equal(3, _hasher.Verifies);

        Assert.All([unknown, wrong, garbage], r => Assert.Equal(IdentityError.InvalidCredentials, r.Error));
    }

    [Fact]
    public async Task Registration_always_creates_role_user_with_hashed_password()
    {
        var user = await RegisterAsync("new@x.test");
        Assert.Equal(Roles.User, user.Role);
        Assert.Equal(AccountStatus.Active, user.Status);
        Assert.DoesNotContain(TestData.Password, user.PasswordHash);
        Assert.Matches(@"^\$2[aby]\$10\$", user.PasswordHash);
    }

    [Fact]
    public async Task Fifth_failure_locks_and_even_the_correct_password_gets_429()
    {
        await RegisterAsync("victim@x.test");
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(IdentityError.InvalidCredentials, (await _accounts.LoginAsync("victim@x.test", TestData.OtherPassword, default)).Error);
        }

        _hasher.Reset();
        var locked = await _accounts.LoginAsync("VICTIM@x.test", TestData.Password, default);
        Assert.Equal(IdentityError.TooManyAttempts, locked.Error);
        Assert.Equal(TimeSpan.FromMinutes(1), locked.RetryAfter);
        Assert.Equal(0, _hasher.Verifies); // đang khóa: không băm

        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.True((await _accounts.LoginAsync("victim@x.test", TestData.Password, default)).Ok);

        // Đăng nhập đúng xóa bộ đếm: lại được sai 4 lần mà không bị khóa.
        for (var i = 0; i < 4; i++)
        {
            await _accounts.LoginAsync("victim@x.test", TestData.OtherPassword, default);
        }

        Assert.True((await _accounts.LoginAsync("victim@x.test", TestData.Password, default)).Ok);
    }

    [Fact]
    public async Task Nonexistent_email_is_throttled_exactly_like_an_existing_one()
    {
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(IdentityError.InvalidCredentials, (await _accounts.LoginAsync("ghost@x.test", TestData.Password, default)).Error);
        }

        var result = await _accounts.LoginAsync("ghost@x.test", TestData.Password, default);
        Assert.Equal(IdentityError.TooManyAttempts, result.Error);
        Assert.Equal(TimeSpan.FromMinutes(1), result.RetryAfter);
    }

    [Fact]
    public async Task Disabled_account_gets_403_only_with_the_correct_password()
    {
        var user = await RegisterAsync("off@x.test");
        await _store.SetStatusAsync(user.Id, AccountStatus.Disabled, null, null, TestData.Now, default);

        Assert.Equal(IdentityError.InvalidCredentials, (await _accounts.LoginAsync("off@x.test", TestData.OtherPassword, default)).Error);
        Assert.Equal(IdentityError.AccountDisabled, (await _accounts.LoginAsync("off@x.test", TestData.Password, default)).Error);
    }

    [Fact]
    public async Task Login_upgrades_a_hash_with_a_lower_work_factor()
    {
        var user = await RegisterAsync("old@x.test");
        var weak = BCrypt.Net.BCrypt.EnhancedHashPassword(TestData.Password, 4);
        await _store.UpdatePasswordHashAsync(user.Id, weak, false, TestData.Now, default);

        Assert.True((await _accounts.LoginAsync("old@x.test", TestData.Password, default)).Ok);
        var upgraded = (await _store.FindByIdAsync(user.Id, default))!.PasswordHash;
        Assert.Matches(@"^\$2[aby]\$10\$", upgraded);
        Assert.Equal(0, (await _store.FindByIdAsync(user.Id, default))!.TokenVersion); // nâng cost không đăng xuất ai
    }

    [Fact]
    public async Task Refresh_rotates_and_reuse_of_a_rotated_token_revokes_the_whole_family()
    {
        await RegisterAsync("r@x.test");
        var first = (await _accounts.LoginAsync("r@x.test", TestData.Password, default)).Value!.Tokens.RefreshToken;

        var second = await _accounts.RefreshAsync(first, default);
        Assert.True(second.Ok);
        var secondToken = second.Value!.Tokens.RefreshToken;
        Assert.NotEqual(first, secondToken);

        // Kẻ cắp trình lại token cũ → từ chối VÀ token mới nhất của chủ cũng chết.
        Assert.Equal(IdentityError.InvalidRefreshToken, (await _accounts.RefreshAsync(first, default)).Error);
        Assert.Equal(IdentityError.InvalidRefreshToken, (await _accounts.RefreshAsync(secondToken, default)).Error);

        var stored = await _store.FindAsync(RefreshTokenFormat.Hash(secondToken), default);
        Assert.Equal(RevokeReasons.ReuseDetected, stored!.RevokedReason);

        // Và token_version tăng: mọi access token đang giữ (của chủ lẫn kẻ cắp) chết ngay.
        Assert.Equal(1, (await _store.FindByIdAsync(second.Value.User.Id, default))!.TokenVersion);
    }

    [Fact]
    public async Task Refresh_respects_sliding_and_absolute_lifetimes()
    {
        await RegisterAsync("life@x.test");
        var token = (await _accounts.LoginAsync("life@x.test", TestData.Password, default)).Value!.Tokens.RefreshToken;

        // Trượt: mỗi 6 ngày refresh một lần thì sống tiếp...
        for (var i = 0; i < 4; i++)
        {
            _time.Advance(TimeSpan.FromDays(6));
            var next = await _accounts.RefreshAsync(token, default);
            Assert.True(next.Ok, $"lần {i + 1}");
            token = next.Value!.Tokens.RefreshToken;
        }

        // ...nhưng không quá 30 ngày từ lần đăng nhập (đang ở ngày 24, hạn họ là ngày 30).
        _time.Advance(TimeSpan.FromDays(6));
        Assert.Equal(IdentityError.InvalidRefreshToken, (await _accounts.RefreshAsync(token, default)).Error);
    }

    [Fact]
    public async Task Refresh_token_unused_for_more_than_7_days_expires()
    {
        await RegisterAsync("idle@x.test");
        var token = (await _accounts.LoginAsync("idle@x.test", TestData.Password, default)).Value!.Tokens.RefreshToken;
        _time.Advance(TimeSpan.FromDays(7));
        Assert.Equal(IdentityError.InvalidRefreshToken, (await _accounts.RefreshAsync(token, default)).Error);
    }

    [Fact]
    public async Task Logout_revokes_the_family_and_is_silent_for_garbage()
    {
        await RegisterAsync("out@x.test");
        var token = (await _accounts.LoginAsync("out@x.test", TestData.Password, default)).Value!.Tokens.RefreshToken;

        await _accounts.LogoutAsync("garbage", default);
        await _accounts.LogoutAsync(null, default);
        await _accounts.LogoutAsync(token, default);

        Assert.Equal(IdentityError.InvalidRefreshToken, (await _accounts.RefreshAsync(token, default)).Error);
    }

    [Fact]
    public async Task Refresh_for_a_disabled_user_fails_and_revokes_their_tokens()
    {
        var user = await RegisterAsync("dis@x.test");
        var token = (await _accounts.LoginAsync("dis@x.test", TestData.Password, default)).Value!.Tokens.RefreshToken;
        await _store.SetStatusAsync(user.Id, AccountStatus.Disabled, null, null, TestData.Now, default);

        Assert.Equal(IdentityError.InvalidRefreshToken, (await _accounts.RefreshAsync(token, default)).Error);
        Assert.NotNull((await _store.FindAsync(RefreshTokenFormat.Hash(token), default))!.RevokedAt);
    }

    [Fact]
    public async Task Change_password_bumps_token_version_revokes_refresh_and_requires_the_current_password()
    {
        var user = await RegisterAsync("cp@x.test");
        var token = (await _accounts.LoginAsync("cp@x.test", TestData.Password, default)).Value!.Tokens.RefreshToken;

        Assert.Equal(IdentityError.InvalidCurrentPassword, (await _accounts.ChangePasswordAsync(user.Id, "wrong current pass!", TestData.OtherPassword, default)).Error);
        Assert.Equal(IdentityError.InvalidPassword, (await _accounts.ChangePasswordAsync(user.Id, TestData.Password, "short", default)).Error);
        Assert.True((await _accounts.ChangePasswordAsync(user.Id, TestData.Password, TestData.OtherPassword, default)).Ok);

        Assert.Equal(1, (await _store.FindByIdAsync(user.Id, default))!.TokenVersion);
        Assert.Equal(IdentityError.InvalidRefreshToken, (await _accounts.RefreshAsync(token, default)).Error);
        Assert.Equal(IdentityError.InvalidCredentials, (await _accounts.LoginAsync("cp@x.test", TestData.Password, default)).Error);
        Assert.True((await _accounts.LoginAsync("cp@x.test", TestData.OtherPassword, default)).Ok);
    }

    [Fact]
    public async Task Change_password_shares_the_login_throttle()
    {
        var user = await RegisterAsync("cpt@x.test");
        for (var i = 0; i < 5; i++)
        {
            await _accounts.ChangePasswordAsync(user.Id, "definitely not it!", TestData.OtherPassword, default);
        }

        Assert.Equal(IdentityError.TooManyAttempts, (await _accounts.ChangePasswordAsync(user.Id, TestData.Password, TestData.OtherPassword, default)).Error);
        Assert.Equal(IdentityError.TooManyAttempts, (await _accounts.LoginAsync("cpt@x.test", TestData.Password, default)).Error);
    }
}
