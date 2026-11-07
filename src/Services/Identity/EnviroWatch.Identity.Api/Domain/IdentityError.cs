namespace EnviroWatch.Identity.Api.Domain;

/// <summary>
/// Mọi lỗi nghiệp vụ mà Domain trả ra. Hosting ánh xạ mỗi giá trị sang đúng một mã ProblemDetails
/// (<c>Hosting/ProblemResults.cs</c>), nên Domain không biết gì về HTTP.
/// </summary>
public enum IdentityError
{
    None = 0,
    InvalidBody,
    InvalidEmail,
    InvalidPassword,
    InvalidDisplayName,
    EmailTaken,
    InvalidCredentials,
    AccountDisabled,
    TooManyAttempts,
    InvalidRefreshToken,
    InvalidCurrentPassword,
    Unauthorized,
    Forbidden,
    InvalidRegion,
    RegionNotFound,
    InvalidSeverity,
    InvalidRules,
    IneffectiveSubscription,
    SubscriptionLimitReached,
    SubscriptionNotFound,
    UserNotFound,
    CannotModifySelf,
    CannotModifyAdmin,
    InvalidReason,
    InvalidQuery,
    InvalidRole,
    InvalidApiKeyName,
    ApiKeyLimitReached,
    ApiKeyNotFound,
}
