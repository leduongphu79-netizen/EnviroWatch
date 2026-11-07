namespace EnviroWatch.Identity.Api.Hosting;

/// <summary>Policy gắn ở route group (design §7.1); handler không tự kiểm vai trò.</summary>
public static class IdentityPolicies
{
    public const string User = "identity:user";
    public const string Developer = "identity:developer";
    public const string Admin = "identity:admin";

    /// <summary>Concurrency limiter cho endpoint băm mật khẩu (design §5.3).</summary>
    public const string PasswordHashing = "password-hashing";
}
