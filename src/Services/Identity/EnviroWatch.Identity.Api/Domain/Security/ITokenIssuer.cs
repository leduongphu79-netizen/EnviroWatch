using EnviroWatch.Identity.Api.Domain.Accounts;

namespace EnviroWatch.Identity.Api.Domain.Security;

/// <summary>Phát hành access token (JWT). Cài đặt: <c>Hosting/Security/JwtTokenIssuer</c>.</summary>
public interface ITokenIssuer
{
    TimeSpan AccessTokenLifetime { get; }

    AccessToken Issue(UserAccount user, DateTimeOffset now);
}

public sealed record AccessToken(string Token, DateTimeOffset ExpiresAt);
