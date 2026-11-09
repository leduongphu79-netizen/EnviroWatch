using EnviroWatch.Identity.Api.Data;

namespace EnviroWatch.Identity.Api.Hosting;

/// <summary>
/// Chạy <see cref="IdentityDbBootstrapper"/> lúc khởi động. Hosted service đăng ký TRƯỚC MassTransit (start tuần tự theo thứ tự đăng
/// ký) và để test <c>WebApplicationFactory</c> gỡ được, không chạm DB thật — như Environmental.
/// </summary>
public sealed class SchemaBootstrapService : IHostedService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<SchemaBootstrapService> _log;
    private bool _completed;

    public SchemaBootstrapService(IServiceScopeFactory scopes, ILogger<SchemaBootstrapService> log)
    {
        _scopes = scopes;
        _log = log;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // Program đã gọi trước khi host start để lỗi thoát sạch; host gọi lại thì không làm gì.
        if (_completed)
        {
            return;
        }

        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await IdentityDbBootstrapper.EnsureSchemaAsync(db, cancellationToken);
        _log.LogInformation("identity_db schema ready (users, subscriptions, refresh_tokens, login_throttle, api_keys)");
        _completed = true;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
