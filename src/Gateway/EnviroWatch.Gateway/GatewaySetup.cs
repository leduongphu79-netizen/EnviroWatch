using EnviroWatch.Gateway.Hosting;
using EnviroWatch.Gateway.Security;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Gateway;

/// <summary>
/// Đăng ký + kiểm cấu hình lúc khởi động. Tách khỏi Program.cs để test dựng ĐÚNG cùng đăng ký này bằng DI thuần (kiểm <c>IStartupValidator</c>
/// tất định, như ConfigurationTests của Identity) thay vì để WebApplicationFactory chết lúc start.
/// </summary>
public static class GatewaySetup
{
    public static IServiceCollection AddGatewayOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<JwtOptions>().Bind(configuration.GetSection(JwtOptions.SectionName)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<JwtOptions>, JwtOptionsValidator>();
        services.AddOptions<GatewayOptions>().Bind(configuration.GetSection(GatewayOptions.SectionName)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<GatewayOptions>, GatewayOptionsValidator>();
        services.AddOptions<RouteTableCheck>().ValidateOnStart();
        services.AddSingleton<IValidateOptions<RouteTableCheck>, RouteTableValidator>();
        return services;
    }
}
