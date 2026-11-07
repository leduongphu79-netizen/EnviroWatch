namespace EnviroWatch.Identity.Api.Domain.Accounts;

/// <summary>Giá trị cột <c>users.status</c>.</summary>
public static class AccountStatus
{
    public const string Active = "active";
    public const string Disabled = "disabled";

    public static bool IsValid(string? status) => status is Active or Disabled;
}
