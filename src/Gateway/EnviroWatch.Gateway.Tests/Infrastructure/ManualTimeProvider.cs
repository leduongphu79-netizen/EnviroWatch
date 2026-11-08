namespace EnviroWatch.Gateway.Tests.Infrastructure;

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
}

public static class TestData
{
    public static readonly DateTimeOffset Now = new(2026, 11, 8, 10, 0, 0, TimeSpan.Zero);

    public const string DevOrigin = "http://localhost:5173";

    /// <summary>Khóa ngẫu nhiên sinh lúc chạy — không có khóa nào viết trong code test.</summary>
    public static string NewSigningKey(int bytes = 48) =>
        Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(bytes));
}
