using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Gateway.ApiKeys;

public enum IntrospectionOutcome
{
    Active,
    Inactive,

    /// <summary>L2 (theo IP) đã cạn: KHÔNG gọi Identity → 429.</summary>
    RateLimited,

    /// <summary>Identity lỗi / chậm / phản hồi lạ, hoặc quá giới hạn đồng thời → 503 fail-closed (design §9).</summary>
    Unavailable,
}

public sealed record IntrospectionResult(IntrospectionOutcome Outcome, string? KeyId = null, Guid? ApiKeyId = null, Guid? UserId = null)
{
    public static readonly IntrospectionResult Inactive = new(IntrospectionOutcome.Inactive);
    public static readonly IntrospectionResult RateLimited = new(IntrospectionOutcome.RateLimited);
    public static readonly IntrospectionResult Unavailable = new(IntrospectionOutcome.Unavailable);

    /// <summary>Chỉ kết quả THẬT của Identity được cache; lỗi và bị chặn thì không (lần sau thử lại).</summary>
    public bool Cacheable => Outcome is IntrospectionOutcome.Active or IntrospectionOutcome.Inactive;
}

/// <summary>
/// Cache kết quả introspect (design §8.3, quyết định câu 15): khóa = SHA-256(key đầy đủ) — key thô không nằm trong bộ nhớ dài hạn; hợp lệ 60 s,
/// không hợp lệ 10 s, hết hạn TUYỆT ĐỐI tính từ lúc nhận phản hồi (không gia hạn khi dùng, không "stale-if-error"); hạn theo
/// <see cref="TimeProvider"/> để test tất định. SINGLE-FLIGHT: nhiều request cùng key lúc cache trượt chỉ có MỘT "chủ" gọi Identity, số còn lại
/// chờ cùng một <see cref="Task"/>. Trần <c>CacheMaxEntries</c>: đầy thì dọn mục hết hạn, rồi mục âm, rồi mục cũ nhất (không bao giờ bỏ mục
/// đang chờ — số mục đang chờ bị chặn bởi L2 và giới hạn đồng thời).
/// </summary>
public sealed class IntrospectionCache
{
    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;
    private readonly IntrospectionSettings _settings;
    private readonly Lock _evictLock = new();

    public IntrospectionCache(IOptions<GatewayOptions> options, TimeProvider time)
    {
        _settings = options.Value.Introspection;
        _time = time;
    }

    public int Count => _entries.Count;

    /// <summary>Chỉ cho test: khóa cache (phải là SHA-256 hex, không bao giờ là key).</summary>
    public IReadOnlyCollection<string> Keys => _entries.Keys.ToArray();

    public static string CacheKey(string apiKey) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(apiKey)));

    /// <summary>
    /// Mục còn hạn hoặc đang chờ → <c>Owner = false</c>, chờ <see cref="Entry.Task"/>. Không có → tạo mục chờ, <c>Owner = true</c>: người gọi
    /// PHẢI gọi <see cref="Complete"/> đúng một lần.
    /// </summary>
    public (Entry Entry, bool Owner) Join(string cacheKey)
    {
        while (true)
        {
            var now = _time.GetUtcNow().UtcTicks;
            if (_entries.TryGetValue(cacheKey, out var existing))
            {
                if (existing.IsPending || existing.ExpiresAt > now)
                {
                    return (existing, false);
                }

                _entries.TryRemove(new KeyValuePair<string, Entry>(cacheKey, existing));
                continue;
            }

            if (_entries.Count >= _settings.CacheMaxEntries)
            {
                Evict(now);
            }

            var created = new Entry(now);
            if (_entries.TryAdd(cacheKey, created))
            {
                return (created, true);
            }
        }
    }

    public void Complete(string cacheKey, Entry entry, IntrospectionResult result)
    {
        if (result.Cacheable)
        {
            var ttl = result.Outcome == IntrospectionOutcome.Active ? _settings.PositiveTtl : _settings.NegativeTtl;
            entry.ExpiresAt = _time.GetUtcNow().UtcTicks + ttl.Ticks;
        }
        else
        {
            _entries.TryRemove(new KeyValuePair<string, Entry>(cacheKey, entry));
        }

        entry.Source.TrySetResult(result);
    }

    private void Evict(long now)
    {
        lock (_evictLock)
        {
            if (_entries.Count < _settings.CacheMaxEntries)
            {
                return;
            }

            var done = _entries.Where(e => !e.Value.IsPending).ToList();
            foreach (var e in done.Where(e => e.Value.ExpiresAt <= now))
            {
                _entries.TryRemove(e);
            }

            // Mục âm trước (rẻ nhất để mất: chỉ tốn thêm một lần hỏi), rồi mục cũ nhất, tới khi dưới trần 10 %.
            var target = _settings.CacheMaxEntries * 9 / 10;
            foreach (var e in done.Where(e => e.Value.ExpiresAt > now)
                         .OrderBy(e => e.Value.Task.IsCompletedSuccessfully && e.Value.Task.Result.Outcome == IntrospectionOutcome.Active ? 1 : 0)
                         .ThenBy(e => e.Value.CreatedAt))
            {
                if (_entries.Count <= target)
                {
                    break;
                }

                _entries.TryRemove(e);
            }
        }
    }

    public sealed class Entry
    {
        public Entry(long createdAt)
        {
            CreatedAt = createdAt;
        }

        public long CreatedAt { get; }

        /// <summary><see cref="long.MaxValue"/> = đang chờ Identity.</summary>
        public long ExpiresAt { get; set; } = long.MaxValue;

        public bool IsPending => !Source.Task.IsCompleted;

        internal TaskCompletionSource<IntrospectionResult> Source { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IntrospectionResult> Task => Source.Task;
    }
}
