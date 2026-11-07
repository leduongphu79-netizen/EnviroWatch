using EnviroWatch.Identity.Api.Domain;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Identity.Api.Hosting;

/// <summary>
/// Dọn định kỳ: refresh token đã hết hạn hơn một ngày, dòng <c>login_throttle</c> không có lần sai nào trong 24 giờ (design §5.3).
/// Bảng throttle có dòng cho cả email không tồn tại, nên không dọn thì kẻ dò email làm nó phình mãi.
/// </summary>
public sealed class MaintenanceService : BackgroundService
{
    private static readonly TimeSpan Retention = TimeSpan.FromDays(1);

    private readonly IRefreshTokenStore _refreshTokens;
    private readonly ILoginThrottleStore _throttle;
    private readonly TimeProvider _time;
    private readonly TimeSpan _interval;
    private readonly ILogger<MaintenanceService> _log;

    public MaintenanceService(
        IRefreshTokenStore refreshTokens, ILoginThrottleStore throttle, TimeProvider time,
        IOptions<IdentityServiceOptions> options, ILogger<MaintenanceService> log)
    {
        _refreshTokens = refreshTokens;
        _throttle = throttle;
        _time = time;
        _interval = options.Value.Maintenance.Interval;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_interval, _time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var cutoff = _time.GetUtcNow() - Retention;
                var tokens = await _refreshTokens.DeleteExpiredAsync(cutoff, stoppingToken);
                var throttles = await _throttle.DeleteStaleAsync(cutoff, stoppingToken);
                if (tokens + throttles > 0)
                {
                    _log.LogInformation("Maintenance removed {Tokens} expired refresh token(s) and {Throttles} stale throttle row(s)", tokens, throttles);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Dọn thất bại không được làm chết service; lần sau thử lại. Chỉ tên kiểu lỗi (message có thể nêu host DB).
                _log.LogWarning("Maintenance run failed ({ExceptionType}); will retry next interval", ex.GetType().Name);
            }
        }
    }
}
