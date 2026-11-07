using EnviroWatch.Contracts.Regions;
using EnviroWatch.Identity.Api.Domain;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.Rules;
using EnviroWatch.Identity.Api.Domain.Security;
using EnviroWatch.Identity.Api.Domain.Subscriptions;
using EnviroWatch.Identity.Api.Hosting;
using EnviroWatch.Identity.Api.Tests.Infrastructure;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>Throttle, khóa ký, refresh token, subscription, vùng, bảng luật — thuần.</summary>
public class PolicyRulesTests
{
    private static readonly LoginThrottlePolicy Throttle = new(new LoginThrottleOptions());

    [Fact]
    public void Throttle_locks_after_5_failures_and_doubles_up_to_15_minutes()
    {
        var now = TestData.Now;
        ThrottleState? state = null;
        var expected = new TimeSpan?[] { null, null, null, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(8), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(15) };

        for (var i = 0; i < expected.Length; i++)
        {
            state = Throttle.RegisterFailure(state, now);
            Assert.Equal(i + 1, state.Failures);
            Assert.Equal(expected[i], state.LockedUntil - now);
            now = state.LockedUntil ?? now.AddSeconds(1);
        }

        // 1000 lần sai vẫn không tràn số.
        for (var i = 0; i < 1000; i++)
        {
            state = Throttle.RegisterFailure(state, now);
        }

        Assert.Equal(TimeSpan.FromMinutes(15), state!.LockedUntil - now);
    }

    [Fact]
    public void Throttle_counter_resets_after_an_hour_without_failures()
    {
        var state = new ThrottleState(4, TestData.Now, null);
        Assert.Equal(5, Throttle.RegisterFailure(state, TestData.Now.AddMinutes(59)).Failures);
        Assert.Equal(1, Throttle.RegisterFailure(state, TestData.Now.AddHours(1)).Failures);
    }

    [Fact]
    public void Retry_after_is_null_when_not_locked_or_lock_expired()
    {
        Assert.Null(LoginThrottlePolicy.RetryAfter(null, TestData.Now));
        Assert.Null(LoginThrottlePolicy.RetryAfter(new ThrottleState(5, TestData.Now, TestData.Now), TestData.Now));
        Assert.Equal(TimeSpan.FromSeconds(30), LoginThrottlePolicy.RetryAfter(new ThrottleState(5, TestData.Now, TestData.Now.AddSeconds(30)), TestData.Now));
    }

    [Fact]
    public void Throttle_key_is_the_same_for_case_variants_of_an_email()
    {
        Assert.Equal(
            LoginThrottlePolicy.KeyFor(EmailAddressRules.NormalizeForLookup(" Alice@X.test")),
            LoginThrottlePolicy.KeyFor(EmailAddressRules.NormalizeForLookup("alice@x.test")));
    }

    public static TheoryData<string?, string> BadSigningKeys => new()
    {
        { null, "rỗng" },
        { "", "rỗng" },
        { "   ", "rỗng" },
        { "REPLACE_WITH_BASE64_OF_48_RANDOM_BYTES", "placeholder" },
        { "change-me-please-use-a-32-plus-char-key", "placeholder" },
        { "this-is-my-placeholder-signing-key-value-0123456789", "placeholder" },
        // Base64 HỢP LỆ (42 byte, 38 giá trị khác nhau): chỉ quy tắc từ khóa placeholder chặn được.
        { "ReplaceMeWithARealKeyReplaceMeWithARealKeyReplaceMeWithA", "placeholder" },
        { "%%%%not-base64%%%%not-base64%%%%not-base64%%%%", "base64" },
        { Convert.ToBase64String(new byte[31].Select((_, i) => (byte)(i * 7 + 1)).ToArray()), "32 byte" },
        { Convert.ToBase64String(Enumerable.Repeat((byte)0x41, 48).ToArray()), "khác nhau" },
    };

    [Theory]
    [MemberData(nameof(BadSigningKeys))]
    public void Bad_signing_keys_are_rejected_with_a_reason_that_does_not_echo_the_value(string? key, string reasonFragment)
    {
        var reason = JwtSigningKeyRules.Check(key);
        Assert.NotNull(reason);
        Assert.Contains(reasonFragment, reason);
        if (!string.IsNullOrWhiteSpace(key))
        {
            Assert.DoesNotContain(key.Trim(), reason);
        }
    }

    [Fact]
    public void Random_48_byte_key_is_accepted()
    {
        Assert.Null(JwtSigningKeyRules.Check(TestData.NewSigningKey()));
    }

    [Fact]
    public void Old_placeholder_is_long_enough_that_a_length_check_alone_would_accept_it()
    {
        // Tài liệu cho lý do có kiểm placeholder riêng (design §6.5).
        Assert.True("change-me-please-use-a-32-plus-char-key".Length >= 32);
    }

    [Fact]
    public void Refresh_tokens_have_prefix_and_256_bits()
    {
        var token = RefreshTokenFormat.Create(new RandomSecretGenerator());
        Assert.StartsWith("ewr_", token);
        Assert.Equal(47, token.Length);
        Assert.True(RefreshTokenFormat.IsWellFormed(token));
        Assert.NotEqual(token, RefreshTokenFormat.Create(new RandomSecretGenerator()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ewr_short")]
    [InlineData("xyz_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("ewr_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("ewr_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA/")]
    public void Malformed_refresh_tokens_are_rejected_before_any_lookup(string? token)
    {
        Assert.False(RefreshTokenFormat.IsWellFormed(token));
    }

    [Theory]
    [InlineData("hanoi", IdentityError.None)]
    [InlineData("b0000001-0000-4000-8000-000000000002", IdentityError.None)]
    [InlineData("HANOI", IdentityError.InvalidRegion)]
    [InlineData("hà-nội", IdentityError.InvalidRegion)]
    [InlineData("b0000001-0000-4000-8000-00000000zz01", IdentityError.InvalidRegion)]
    [InlineData("", IdentityError.InvalidRegion)]
    [InlineData("atlantis", IdentityError.RegionNotFound)]
    [InlineData("b0000001-0000-4000-8000-000000000099", IdentityError.RegionNotFound)]
    public void Region_resolution(string raw, IdentityError expected)
    {
        Assert.Equal(expected, RegionResolver.Resolve(raw).Error);
    }

    [Fact]
    public void Subscription_defaults_to_all_rules_warning_enabled()
    {
        var (error, valid) = SubscriptionValidator.Validate(new SubscriptionInput(null, null, null));
        Assert.Equal(IdentityError.None, error);
        Assert.Equal(new ValidSubscription(Severity.Warning, null, true), valid);
    }

    public static TheoryData<string?, string?[]?, IdentityError> SubscriptionCases => new()
    {
        { "Warning", null, IdentityError.InvalidSeverity },
        { "info", null, IdentityError.InvalidSeverity },
        { "warning", [], IdentityError.InvalidRules },
        { "warning", ["no-such-rule"], IdentityError.InvalidRules },
        { "warning", ["AQI-UNHEALTHY"], IdentityError.InvalidRules },
        { "warning", ["aqi-unhealthy", "aqi-unhealthy"], IdentityError.InvalidRules },
        { "warning", [null], IdentityError.InvalidRules },
        { "warning", Enumerable.Repeat("storm", 12).ToArray(), IdentityError.InvalidRules },
        { "critical", ["aqi-unhealthy"], IdentityError.IneffectiveSubscription },
        { "critical", ["aqi-unhealthy", "heat-stress"], IdentityError.IneffectiveSubscription },
        { "critical", ["aqi-unhealthy", "aqi-very-unhealthy"], IdentityError.None },
        { "warning", ["aqi-very-unhealthy"], IdentityError.None },
    };

    [Theory]
    [MemberData(nameof(SubscriptionCases))]
    public void Subscription_validation(string? severity, string?[]? rules, IdentityError expected)
    {
        Assert.Equal(expected, SubscriptionValidator.Validate(new SubscriptionInput(severity, rules, true)).Error);
    }

    [Fact]
    public void Rule_ids_are_stored_in_catalog_order_regardless_of_input_order()
    {
        var (_, valid) = SubscriptionValidator.Validate(new SubscriptionInput("warning", ["storm", "aqi-unhealthy"], true));
        Assert.Equal([AlertRuleCatalog.FindByCode("aqi-unhealthy")!.Id, AlertRuleCatalog.FindByCode("storm")!.Id], valid!.RuleIds);
    }

    [Fact]
    public void Rule_catalog_has_the_11_frozen_guids()
    {
        var expected = new Dictionary<string, string>
        {
            ["aqi-unhealthy"] = "a1000001-0000-4000-8000-000000000001",
            ["aqi-very-unhealthy"] = "a1000001-0000-4000-8000-000000000002",
            ["uv-very-high"] = "a1000001-0000-4000-8000-000000000003",
            ["extreme-heat"] = "a1000001-0000-4000-8000-000000000004",
            ["harmful-noise"] = "a1000001-0000-4000-8000-000000000005",
            ["strong-wind"] = "a1000001-0000-4000-8000-000000000006",
            ["heavy-rain"] = "a1000001-0000-4000-8000-000000000007",
            ["respiratory-risk"] = "a1000002-0000-4000-8000-000000000001",
            ["heat-stress"] = "a1000002-0000-4000-8000-000000000002",
            ["sun-and-heat"] = "a1000002-0000-4000-8000-000000000003",
            ["storm"] = "a1000002-0000-4000-8000-000000000004",
        };

        Assert.Equal(expected.Keys, AlertRuleCatalog.All.Select(r => r.Code));
        foreach (var rule in AlertRuleCatalog.All)
        {
            Assert.Equal(Guid.Parse(expected[rule.Code]), rule.Id);
        }

        Assert.Equal(11, AlertRuleCatalog.All.Select(r => r.Id).Distinct().Count());
        Assert.Equal(7, AlertRuleCatalog.All.Count(r => !r.IsComposite));
    }

    [Fact]
    public void Max_subscriptions_cannot_exceed_number_of_regions()
    {
        Assert.Equal(28, RegionCatalog.All.Count);
    }

    [Fact]
    public void Every_domain_error_has_a_problem_mapping()
    {
        foreach (var error in Enum.GetValues<IdentityError>().Where(e => e != IdentityError.None))
        {
            Assert.True(ProblemResults.Covers(error), $"{error} chưa có mã ProblemDetails");
        }
    }
}
