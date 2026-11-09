using EnviroWatch.Environmental.Api.Data;

namespace EnviroWatch.Environmental.Api.Hosting;

/// <summary>
/// Chạy <see cref="EnvironmentalDbBootstrapper"/> lúc khởi động. Là hosted service (không phải code trước
/// <c>app.Run()</c>) vì hai lý do: được đăng ký TRƯỚC MassTransit nên bảng có trước khi bus nhận message đầu tiên
/// (hosted service start tuần tự theo thứ tự đăng ký), và test WebApplicationFactory gỡ được nó để không chạm DB thật.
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
        var db = scope.ServiceProvider.GetRequiredService<EnvironmentalDbContext>();
        await EnvironmentalDbBootstrapper.EnsureSchemaAsync(db, cancellationToken);
        _log.LogInformation("environmental_db schema ready (readings)");
        _completed = true;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
