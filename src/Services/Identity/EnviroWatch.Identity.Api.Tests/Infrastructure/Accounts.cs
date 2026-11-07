using EnviroWatch.Identity.Api.Domain.Accounts;

namespace EnviroWatch.Identity.Api.Tests.Infrastructure;

/// <summary>Tạo tài khoản test qua API thật; admin được nâng quyền trực tiếp trong store (như CLI --grant-admin làm).</summary>
public static class Accounts
{
    public static async Task<(Guid Id, string Email, string Token, string Refresh)> UserAsync(ApiClient api, string prefix = "u")
    {
        var email = TestData.UniqueEmail(prefix);
        var login = await api.SignUpAsync(email);
        return (login.GetProperty("user").GetProperty("id").GetGuid(), email,
            login.GetProperty("accessToken").GetString()!, login.GetProperty("refreshToken").GetString()!);
    }

    public static async Task<(Guid Id, string Email, string Token)> AdminAsync(IdentityApiFactory factory, ApiClient api)
    {
        var email = TestData.UniqueEmail("admin");
        await api.RegisterOkAsync(email);
        var user = await factory.Store.FindByEmailAsync(email, default);
        await factory.Store.SetRoleAsync(user!.Id, Roles.Admin, factory.Time.GetUtcNow(), default);
        var login = await ApiClient.JsonAsync(await api.LoginAsync(email));
        return (user.Id, email, login.GetProperty("accessToken").GetString()!);
    }
}
