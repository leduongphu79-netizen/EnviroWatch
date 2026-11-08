using System.Collections.Concurrent;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Gateway.RateLimiting;

/// <summary>
/// Trần cứng số phân vùng IP (design §4.2). Mọi lớp phân vùng theo IP (L1, L2, L3 ẩn danh) dùng khóa do lớp này trả về, nên kẻ tấn công đổi IP
/// liên tục không làm bộ nhớ của BẤT KỲ limiter nào vượt <c>MaxPartitions</c> + 1. Khi đầy: IP mới dùng chung phân vùng <see cref="Overflow"/>
/// (hạn mức nhỏ) và ghi ĐÚNG MỘT dòng Warning, tối đa một lần / phút (quyết định bổ sung §14).
/// </summary>
/// <remarks>
/// IP đã biết được dọn khi rảnh quá 2 cửa sổ (limiter của nó chắc chắn đã đầy lại). Đếm bằng <see cref="Interlocked"/> vì
/// <c>ConcurrentDictionary.Count</c> khóa mọi phân đoạn — quá đắt cho mỗi request.
/// </remarks>
public sealed class ClientPartitionRegistry
{
    public const string Overflow = "overflow";

    private static readonly TimeSpan WarningInterval = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, long> _lastSeen = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;
    private readonly ILogger<ClientPartitionRegistry> _log;
    private readonly int _max;
    private readonly long _idleTicks;
    private readonly long _sweepEveryTicks;
    private readonly Lock _sweepLock = new();
    private int _count;
    private long _lastSweep;
    private long _lastWarning = long.MinValue;

    public ClientPartitionRegistry(IOptions<GatewayOptions> options, TimeProvider time, ILogger<ClientPartitionRegistry> log)
    {
        var settings = options.Value.RateLimiting;
        _max = settings.MaxPartitions;
        _idleTicks = (settings.Window * 2).Ticks;
        _sweepEveryTicks = settings.Window.Ticks;
        _time = time;
        _log = log;
        _lastSweep = time.GetUtcNow().UtcTicks;
    }

    public int Count => Volatile.Read(ref _count);

    public string Resolve(string networkKey)
    {
        var now = _time.GetUtcNow().UtcTicks;
        SweepIfDue(now);

        if (_lastSeen.TryGetValue(networkKey, out var previous))
        {
            // TryUpdate (không phải indexer): nếu lượt dọn vừa xóa khóa này thì KHÔNG thêm lại mà không đếm.
            _lastSeen.TryUpdate(networkKey, now, previous);
            return networkKey;
        }

        if (Interlocked.Increment(ref _count) <= _max)
        {
            if (_lastSeen.TryAdd(networkKey, now))
            {
                return networkKey;
            }

            // Request khác cùng IP vừa thêm trước — không tốn chỗ.
            Interlocked.Decrement(ref _count);
            return networkKey;
        }

        Interlocked.Decrement(ref _count);
        WarnFull(now);
        return Overflow;
    }

    private void WarnFull(long now)
    {
        var last = Interlocked.Read(ref _lastWarning);
        if (last != long.MinValue && now - last < WarningInterval.Ticks)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _lastWarning, now, last) == last)
        {
            _log.LogWarning(
                "Rate limit partition table is full ({MaxPartitions} client networks); new clients now share the overflow partition",
                _max);
        }
    }

    private void SweepIfDue(long now)
    {
        if (now - Interlocked.Read(ref _lastSweep) < _sweepEveryTicks || !_sweepLock.TryEnter())
        {
            return;
        }

        try
        {
            Interlocked.Exchange(ref _lastSweep, now);
            foreach (var (key, seen) in _lastSeen)
            {
                if (now - seen > _idleTicks && _lastSeen.TryRemove(new KeyValuePair<string, long>(key, seen)))
                {
                    Interlocked.Decrement(ref _count);
                }
            }
        }
        finally
        {
            _sweepLock.Exit();
        }
    }
}
