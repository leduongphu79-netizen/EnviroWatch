using System.Security.Cryptography;
using System.Text;

namespace EnviroWatch.Identity.Api.Domain.Accounts;

/// <summary>Trạng thái throttle của một email (một dòng <c>login_throttle</c>). <c>Failures = 0</c> = chưa có lần sai nào.</summary>
public sealed record ThrottleState(int Failures, DateTimeOffset LastFailureAt, DateTimeOffset? LockedUntil);

/// <summary>
/// Chống brute-force theo email (design §5.3). Thuần: chỉ tính trạng thái kế tiếp, store lo phần nguyên tử.
/// <c>MaxFailures</c> lần sai liên tiếp → khóa <c>InitialLockout</c>; mỗi lần sai tiếp theo (sau khi hết khóa) gấp đôi, trần
/// <c>MaxLockout</c>. Lần sai cuối cũ hơn <c>ResetAfter</c> → đếm lại từ 1.
/// </summary>
public sealed class LoginThrottlePolicy
{
    private readonly LoginThrottleOptions _options;

    public LoginThrottlePolicy(LoginThrottleOptions options)
    {
        _options = options;
    }

    /// <summary>
    /// Khóa theo SHA-256 của email đã chuẩn hóa, áp cả cho email KHÔNG tồn tại — nếu không, việc bị 429 hay không sẽ lộ
    /// email nào có thật.
    /// </summary>
    public static byte[] KeyFor(string lookupEmail) => SHA256.HashData(Encoding.UTF8.GetBytes(lookupEmail));

    /// <summary>Còn bị khóa → thời gian phải chờ; không → <c>null</c>.</summary>
    public static TimeSpan? RetryAfter(ThrottleState? state, DateTimeOffset now) =>
        state?.LockedUntil is { } until && until > now ? until - now : null;

    public ThrottleState RegisterFailure(ThrottleState? state, DateTimeOffset now)
    {
        var failures = state is null || state.Failures <= 0 || now - state.LastFailureAt >= _options.ResetAfter
            ? 1
            : state.Failures + 1;

        DateTimeOffset? lockedUntil = null;
        if (failures >= _options.MaxFailures)
        {
            var doublings = failures - _options.MaxFailures;
            var lockout = doublings >= 20
                ? _options.MaxLockout
                : TimeSpan.FromTicks(Math.Min(_options.MaxLockout.Ticks, _options.InitialLockout.Ticks * (1L << doublings)));
            lockedUntil = now + lockout;
        }

        return new ThrottleState(failures, now, lockedUntil);
    }
}
