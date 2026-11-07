using System.Globalization;
using EnviroWatch.Identity.Api.Domain;
using EnviroWatch.Identity.Api.Domain.Accounts;

namespace EnviroWatch.Identity.Api.Hosting;

/// <summary>
/// Lỗi dạng <c>application/problem+json</c> (design §11). <c>detail</c> CHỈ là câu viết sẵn: không phản chiếu input, không nêu
/// đường dẫn nội bộ (service nằm sau Gateway, URL công khai khác), không nêu lý do thật của lỗi đăng nhập.
/// </summary>
public static class ProblemResults
{
    private const string TypeBase = "https://envirowatch.local/problems/";

    private static readonly Dictionary<IdentityError, (int Status, string Code, string Title, string Detail)> Map = new()
    {
        [IdentityError.InvalidBody] = (400, "invalid-body", "Invalid request body", "The request body must be a JSON object of at most 16 KB with the documented fields and types."),
        [IdentityError.InvalidEmail] = (400, "invalid-email", "Invalid email", "Email must be a plain ASCII address such as name@example.com (at most 254 characters, no quotes, spaces or comments)."),
        [IdentityError.InvalidPassword] = (400, "invalid-password", "Invalid password",
            $"Password must be {PasswordPolicy.MinRunes} to {PasswordPolicy.MaxRunes} characters, must not contain control characters, must not be a common or repetitive password, and must not be your email address."),
        [IdentityError.InvalidDisplayName] = (400, "invalid-display-name", "Invalid display name",
            $"Display name is required and must be 1 to {TextRules.MaxDisplayNameRunes} characters without control or formatting characters."),
        [IdentityError.EmailTaken] = (409, "email-taken", "Email already registered", "An account with this email address already exists."),
        [IdentityError.InvalidCredentials] = (401, "invalid-credentials", "Invalid credentials", "Email or password is incorrect."),
        [IdentityError.AccountDisabled] = (403, "account-disabled", "Account disabled", "This account has been disabled by an administrator."),
        [IdentityError.TooManyAttempts] = (429, "too-many-attempts", "Too many attempts", "Too many attempts. Wait before trying again."),
        [IdentityError.InvalidRefreshToken] = (401, "invalid-refresh-token", "Invalid refresh token", "The refresh token is invalid, expired or revoked. Sign in again."),
        [IdentityError.InvalidCurrentPassword] = (400, "invalid-current-password", "Current password incorrect", "The current password is incorrect."),
        [IdentityError.Unauthorized] = (401, "unauthorized", "Unauthorized", "A valid access token is required."),
        [IdentityError.Forbidden] = (403, "forbidden", "Forbidden", "Your role does not allow this operation."),
        [IdentityError.InvalidRegion] = (400, "invalid-region", "Invalid region",
            "Region must be a lowercase slug (for example 'hanoi') or a GUID in the form xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx."),
        [IdentityError.RegionNotFound] = (404, "region-not-found", "Region not found", "No monitored region matches this identifier."),
        [IdentityError.InvalidSeverity] = (400, "invalid-severity", "Invalid severity", "minSeverity must be 'warning' or 'critical'."),
        [IdentityError.InvalidRules] = (400, "invalid-rules", "Invalid rules",
            "rules must be null (all rules) or a non-empty list of distinct rule codes from the alert-rules endpoint."),
        [IdentityError.IneffectiveSubscription] = (400, "ineffective-subscription", "Subscription would never trigger",
            "None of the selected rules has a severity at or above minSeverity."),
        [IdentityError.SubscriptionLimitReached] = (409, "subscription-limit-reached", "Subscription limit reached",
            "You already have the maximum number of region subscriptions. Remove one first."),
        [IdentityError.SubscriptionNotFound] = (404, "subscription-not-found", "Subscription not found", "You have no subscription for this region."),
        [IdentityError.UserNotFound] = (404, "user-not-found", "User not found", "No account matches this identifier."),
        [IdentityError.CannotModifySelf] = (409, "cannot-modify-self", "Cannot modify own account", "Administrators cannot disable or change the role of their own account."),
        [IdentityError.CannotModifyAdmin] = (409, "cannot-modify-admin", "Cannot modify administrator", "Administrator accounts can only be changed with the server command line."),
        [IdentityError.InvalidReason] = (400, "invalid-reason", "Invalid reason",
            $"Reason must be at most {TextRules.MaxReasonRunes} characters without control or formatting characters."),
        [IdentityError.InvalidQuery] = (400, "invalid-query", "Invalid query",
            "page must be a whole number ≥ 1, pageSize 1 to 100, role one of user/developer/admin, status active/disabled; each at most once."),
        [IdentityError.InvalidRole] = (400, "invalid-role", "Invalid role", "role must be 'user' or 'developer'."),
        [IdentityError.InvalidApiKeyName] = (400, "invalid-api-key-name", "Invalid API key name",
            "Name is required and must be 1 to 100 characters without control or formatting characters."),
        [IdentityError.ApiKeyLimitReached] = (409, "api-key-limit-reached", "API key limit reached", "You already have the maximum number of active API keys. Revoke one first."),
        [IdentityError.ApiKeyNotFound] = (404, "api-key-not-found", "API key not found", "You have no API key with this identifier."),
    };

    public static IResult For<T>(Result<T> result, HttpContext ctx) where T : class => For(result.Error, ctx, result.RetryAfter);

    public static IResult For(IdentityError error, HttpContext ctx, TimeSpan? retryAfter = null)
    {
        var (status, code, title, detail) = Map.TryGetValue(error, out var entry)
            ? entry
            : (500, "internal", "Internal Server Error", "An unexpected error occurred.");

        if (retryAfter is { } wait)
        {
            ctx.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        return Results.Problem(
            statusCode: status,
            type: TypeBase + code,
            title: title,
            detail: detail,
            extensions: new Dictionary<string, object?> { ["traceId"] = ctx.TraceIdentifier });
    }

    /// <summary>Có mục cho mọi lỗi Domain (trừ <see cref="IdentityError.None"/>) — test kiểm.</summary>
    public static bool Covers(IdentityError error) => Map.ContainsKey(error);
}
