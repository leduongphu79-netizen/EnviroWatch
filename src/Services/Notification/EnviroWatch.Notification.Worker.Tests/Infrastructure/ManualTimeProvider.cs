namespace EnviroWatch.Notification.Worker.Tests.Infrastructure;

/// <summary>Đồng hồ điều khiển bằng tay (không cần package Microsoft.Extensions.TimeProvider.Testing).</summary>
public sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now;

    public ManualTimeProvider(DateTimeOffset now)
    {
        _now = now;
    }

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;

    public void Set(DateTimeOffset now) => _now = now;
}
