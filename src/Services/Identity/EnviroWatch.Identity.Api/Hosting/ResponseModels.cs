using EnviroWatch.Contracts.Regions;
using EnviroWatch.Identity.Api.Domain;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.ApiKeys;
using EnviroWatch.Identity.Api.Domain.Rules;
using EnviroWatch.Identity.Api.Domain.Subscriptions;

namespace EnviroWatch.Identity.Api.Hosting;

// Hình dạng JSON của API (camelCase mặc định). Tách khỏi Domain: không DTO nào có hash, token_version, version, trạng thái throttle.

public sealed record ProfileDto(Guid Id, string Email, string DisplayName, string Role, DateTimeOffset CreatedAt)
{
    public static ProfileDto Create(UserAccount u) => new(u.Id, u.Email, u.DisplayName, u.Role, u.CreatedAt);
}

public sealed record TokenResponse(
    string AccessToken, string TokenType, int ExpiresIn, DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken, DateTimeOffset RefreshTokenExpiresAt, ProfileDto User)
{
    public static TokenResponse Create(SessionResult s, TimeSpan accessLifetime) => new(
        s.Tokens.AccessToken, "Bearer", (int)accessLifetime.TotalSeconds, s.Tokens.AccessExpiresAt,
        s.Tokens.RefreshToken, s.Tokens.RefreshExpiresAt, ProfileDto.Create(s.User));
}

public sealed record RegionRefDto(Guid Id, string Slug, string Name, string Country)
{
    public static RegionRefDto Create(Region r) => new(r.Id, r.Slug, r.Name, r.Country);
}

public sealed record RuleRefDto(Guid Id, string Code, string Name, string Severity)
{
    public static RuleRefDto Create(AlertRuleInfo r) => new(r.Id, r.Code, r.Name, r.Severity);
}

/// <param name="Rules"><c>null</c> = mọi luật (giữ <c>null</c> trong JSON, không bỏ trường).</param>
public sealed record SubscriptionDto(
    RegionRefDto Region, string MinSeverity, IReadOnlyList<RuleRefDto>? Rules, bool Enabled, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)
{
    public static SubscriptionDto Create(UserSubscription s) => new(
        RegionRefDto.Create(RegionCatalog.GetById(s.RegionId)),
        s.MinSeverity,
        s.RuleIds?.Select(id => AlertRuleCatalog.Find(id)).OfType<AlertRuleInfo>().Select(RuleRefDto.Create).ToArray(),
        s.Enabled,
        s.CreatedAt,
        s.UpdatedAt);
}

public sealed record ConditionDto(string Metric, string Comparator, double Threshold);

public sealed record AlertRuleDto(Guid Id, string Code, string Name, string Severity, string Kind, IReadOnlyList<ConditionDto> Conditions)
{
    public static AlertRuleDto Create(AlertRuleInfo r) => new(
        r.Id, r.Code, r.Name, r.Severity, r.IsComposite ? "composite" : "single",
        r.Conditions.Select(c => new ConditionDto(c.Metric, c.Comparator, c.Threshold)).ToArray());
}

/// <summary>Cho admin: có email đầy đủ (cần để kiểm duyệt; đây là phản hồi, không phải log).</summary>
public sealed record AdminUserDto(
    Guid Id, string Email, string DisplayName, string Role, string Status, DateTimeOffset CreatedAt,
    DateTimeOffset? DisabledAt, Guid? DisabledBy, string? DisabledReason)
{
    public static AdminUserDto Create(UserAccount u) =>
        new(u.Id, u.Email, u.DisplayName, u.Role, u.Status, u.CreatedAt, u.DisabledAt, u.DisabledBy, u.DisabledReason);
}

/// <summary>Danh sách key: KHÔNG có key đầy đủ, KHÔNG có hash — chỉ tiền tố công khai để nhận diện.</summary>
public sealed record ApiKeyDto(
    Guid Id, string Name, string Prefix, IReadOnlyList<string> Scopes, DateTimeOffset CreatedAt, DateTimeOffset? LastUsedAt, DateTimeOffset? RevokedAt)
{
    public static ApiKeyDto Create(ApiKey k) =>
        new(k.Id, k.Name, ApiKeyFormat.DisplayPrefix(k.KeyId), k.Scopes, k.CreatedAt, k.LastUsedAt, k.RevokedAt);
}

/// <summary>Phản hồi DUY NHẤT có <see cref="Key"/> đầy đủ (lúc tạo).</summary>
public sealed record CreatedApiKeyDto(Guid Id, string Name, string Prefix, string Key, IReadOnlyList<string> Scopes, DateTimeOffset CreatedAt)
{
    public static CreatedApiKeyDto Create(CreatedApiKey c) =>
        new(c.Key.Id, c.Key.Name, ApiKeyFormat.DisplayPrefix(c.Key.KeyId), c.FullKey, c.Key.Scopes, c.Key.CreatedAt);
}

public sealed record PageDto<T>(IReadOnlyList<T> Items, int Page, int PageSize, long Total);

public static class PageDto
{
    public static PageDto<AdminUserDto> Create(UserPage p) => new(p.Items.Select(AdminUserDto.Create).ToArray(), p.Page, p.PageSize, p.Total);
}
