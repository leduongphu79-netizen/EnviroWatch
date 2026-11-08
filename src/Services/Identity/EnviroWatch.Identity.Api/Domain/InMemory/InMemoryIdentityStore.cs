using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.ApiKeys;
using EnviroWatch.Identity.Api.Domain.Subscriptions;
using EnviroWatch.Identity.Api.Domain.SubscriptionSync;

namespace EnviroWatch.Identity.Api.Domain.InMemory;

/// <summary>
/// Cài đặt in-memory của mọi store, cùng ngữ nghĩa với bản Postgres: email UNIQUE, (user, vùng) UNIQUE, xoay vòng refresh token
/// nguyên tử, giới hạn subscription kiểm-và-chèn nguyên tử, xóa user thì xóa theo. Một khóa chung cho mọi thao tác — đủ cho test,
/// không dùng ở production.
/// </summary>
public sealed class InMemoryIdentityStore : IUserStore, IRefreshTokenStore, ILoginThrottleStore, ISubscriptionStore, IApiKeyStore, ISnapshotOutbox
{
    private readonly Dictionary<Guid, long> _publishedVersions = [];
    private readonly Dictionary<Guid, ApiKey> _apiKeys = [];
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, UserAccount> _users = [];
    private readonly Dictionary<string, RefreshTokenRecord> _refreshByHash = [];
    private readonly Dictionary<string, ThrottleState> _throttle = [];
    private readonly Dictionary<(Guid UserId, Guid RegionId), UserSubscription> _subscriptions = [];

    // ---------------- users ----------------

    public Task<bool> TryCreateAsync(UserAccount user, CancellationToken ct)
    {
        lock (_gate)
        {
            if (_users.Values.Any(u => u.Email == user.Email))
            {
                return Task.FromResult(false);
            }

            _users[user.Id] = user;
            return Task.FromResult(true);
        }
    }

    public Task<UserAccount?> FindByIdAsync(Guid id, CancellationToken ct)
    {
        lock (_gate)
        {
            return Task.FromResult(_users.GetValueOrDefault(id));
        }
    }

    public Task<UserAccount?> FindByEmailAsync(string normalizedEmail, CancellationToken ct)
    {
        lock (_gate)
        {
            return Task.FromResult(_users.Values.FirstOrDefault(u => u.Email == normalizedEmail));
        }
    }

    public Task<UserAccount?> UpdateDisplayNameAsync(Guid id, string displayName, DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult(Update(id, u => u with { DisplayName = displayName, Version = u.Version + 1, UpdatedAt = now }));

    public Task<bool> UpdatePasswordHashAsync(Guid id, string passwordHash, bool bumpTokenVersion, DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult(Update(id, u => u with
        {
            PasswordHash = passwordHash,
            TokenVersion = u.TokenVersion + (bumpTokenVersion ? 1 : 0),
            UpdatedAt = now,
        }) is not null);

    public Task<UserAccount?> SetStatusAsync(Guid id, string status, Guid? changedBy, string? reason, DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult(Update(id, u => u.Status == status ? u : u with
        {
            Status = status,
            DisabledAt = status == AccountStatus.Disabled ? now : null,
            DisabledBy = status == AccountStatus.Disabled ? changedBy : null,
            DisabledReason = status == AccountStatus.Disabled ? reason : null,
            TokenVersion = u.TokenVersion + (status == AccountStatus.Disabled ? 1 : 0),
            Version = u.Version + 1,
            UpdatedAt = now,
        }));

    public Task<UserAccount?> SetRoleAsync(Guid id, string role, DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult(Update(id, u => u.Role == role ? u : u with { Role = role, TokenVersion = u.TokenVersion + 1, UpdatedAt = now }));

    public Task<bool> BumpTokenVersionAsync(Guid id, DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult(Update(id, u => u with { TokenVersion = u.TokenVersion + 1, UpdatedAt = now }) is not null);

    public Task<UserPage> ListAsync(UserQuery query, CancellationToken ct)
    {
        lock (_gate)
        {
            var matching = _users.Values
                .Where(u => (query.Role is null || u.Role == query.Role) && (query.Status is null || u.Status == query.Status))
                .OrderBy(u => u.CreatedAt).ThenBy(u => u.Id)
                .ToList();
            var items = matching.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToList();
            return Task.FromResult(new UserPage(items, query.Page, query.PageSize, matching.Count));
        }
    }

    // ---------------- refresh tokens ----------------

    public Task CreateAsync(RefreshTokenRecord token, CancellationToken ct)
    {
        lock (_gate)
        {
            _refreshByHash.Add(Convert.ToHexString(token.TokenHash), token);
            return Task.CompletedTask;
        }
    }

    public Task<RefreshTokenRecord?> FindAsync(byte[] tokenHash, CancellationToken ct)
    {
        lock (_gate)
        {
            return Task.FromResult(_refreshByHash.GetValueOrDefault(Convert.ToHexString(tokenHash)));
        }
    }

    public Task<RefreshTokenRecord?> RotateAsync(
        byte[] presentedHash, Guid newId, byte[] newHash, DateTimeOffset now, TimeSpan slidingLifetime, CancellationToken ct)
    {
        lock (_gate)
        {
            var key = Convert.ToHexString(presentedHash);
            if (!_refreshByHash.TryGetValue(key, out var old) || !old.IsActiveAt(now))
            {
                return Task.FromResult<RefreshTokenRecord?>(null);
            }

            _refreshByHash[key] = old with { RevokedAt = now, RevokedReason = RevokeReasons.Rotated };
            var expires = now + slidingLifetime < old.FamilyExpiresAt ? now + slidingLifetime : old.FamilyExpiresAt;
            var replacement = new RefreshTokenRecord(newId, old.UserId, old.FamilyId, newHash, now, expires, old.FamilyExpiresAt, null, null);
            _refreshByHash.Add(Convert.ToHexString(newHash), replacement);
            return Task.FromResult<RefreshTokenRecord?>(replacement);
        }
    }

    public Task<int> RevokeFamilyAsync(Guid familyId, string reason, DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult(RevokeWhere(t => t.FamilyId == familyId, reason, now));

    public Task<int> RevokeAllForUserAsync(Guid userId, string reason, DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult(RevokeWhere(t => t.UserId == userId, reason, now));

    public Task<int> DeleteExpiredAsync(DateTimeOffset before, CancellationToken ct)
    {
        lock (_gate)
        {
            var expired = _refreshByHash.Where(kv => kv.Value.ExpiresAt < before || kv.Value.FamilyExpiresAt < before).Select(kv => kv.Key).ToList();
            expired.ForEach(k => _refreshByHash.Remove(k));
            return Task.FromResult(expired.Count);
        }
    }

    // ---------------- login throttle ----------------

    public Task<ThrottleState?> GetAsync(byte[] key, CancellationToken ct)
    {
        lock (_gate)
        {
            return Task.FromResult(_throttle.GetValueOrDefault(Convert.ToHexString(key)));
        }
    }

    public Task<ThrottleState> RecordFailureAsync(byte[] key, Func<ThrottleState?, ThrottleState> next, DateTimeOffset now, CancellationToken ct)
    {
        lock (_gate)
        {
            var k = Convert.ToHexString(key);
            var state = next(_throttle.GetValueOrDefault(k));
            _throttle[k] = state;
            return Task.FromResult(state);
        }
    }

    public Task ClearAsync(byte[] key, CancellationToken ct)
    {
        lock (_gate)
        {
            _throttle.Remove(Convert.ToHexString(key));
            return Task.CompletedTask;
        }
    }

    public Task<int> DeleteStaleAsync(DateTimeOffset lastFailureBefore, CancellationToken ct)
    {
        lock (_gate)
        {
            var stale = _throttle
                .Where(kv => kv.Value.LastFailureAt < lastFailureBefore && (kv.Value.LockedUntil is null || kv.Value.LockedUntil < lastFailureBefore))
                .Select(kv => kv.Key).ToList();
            stale.ForEach(k => _throttle.Remove(k));
            return Task.FromResult(stale.Count);
        }
    }

    // ---------------- subscriptions ----------------

    public Task<IReadOnlyList<UserSubscription>> ListAsync(Guid userId, CancellationToken ct)
    {
        lock (_gate)
        {
            IReadOnlyList<UserSubscription> list = _subscriptions.Values
                .Where(s => s.UserId == userId)
                .OrderBy(s => s.CreatedAt).ThenBy(s => s.RegionId)
                .ToList();
            return Task.FromResult(list);
        }
    }

    public Task<UpsertOutcome> UpsertAsync(
        Guid userId, Guid regionId, string minSeverity, IReadOnlyList<Guid>? ruleIds, bool enabled,
        int maxPerUser, DateTimeOffset now, CancellationToken ct)
    {
        lock (_gate)
        {
            if (!_users.TryGetValue(userId, out var user))
            {
                return Task.FromResult(new UpsertOutcome(UpsertStatus.UserMissing, null));
            }

            var rules = ruleIds?.ToArray();
            UpsertOutcome outcome;
            if (_subscriptions.TryGetValue((userId, regionId), out var existing))
            {
                var updated = existing with { MinSeverity = minSeverity, RuleIds = rules, Enabled = enabled, UpdatedAt = now };
                _subscriptions[(userId, regionId)] = updated;
                outcome = new UpsertOutcome(UpsertStatus.Updated, updated);
            }
            else
            {
                if (_subscriptions.Keys.Count(k => k.UserId == userId) >= maxPerUser)
                {
                    return Task.FromResult(new UpsertOutcome(UpsertStatus.LimitReached, null));
                }

                var created = new UserSubscription(Guid.NewGuid(), userId, regionId, minSeverity, rules, enabled, now, now);
                _subscriptions[(userId, regionId)] = created;
                outcome = new UpsertOutcome(UpsertStatus.Created, created);
            }

            _users[userId] = user with { Version = user.Version + 1 };
            return Task.FromResult(outcome);
        }
    }

    public Task<bool> DeleteAsync(Guid userId, Guid regionId, CancellationToken ct)
    {
        lock (_gate)
        {
            if (!_subscriptions.Remove((userId, regionId)))
            {
                return Task.FromResult(false);
            }

            if (_users.TryGetValue(userId, out var user))
            {
                _users[userId] = user with { Version = user.Version + 1 };
            }

            return Task.FromResult(true);
        }
    }

    // ---------------- API keys (Tầng 2) ----------------

    public Task<bool> TryCreateAsync(ApiKey key, int maxActive, CancellationToken ct)
    {
        lock (_gate)
        {
            if (!_users.ContainsKey(key.UserId) || _apiKeys.Values.Count(k => k.UserId == key.UserId && k.IsActive) >= maxActive
                || _apiKeys.Values.Any(k => k.KeyId == key.KeyId))
            {
                return Task.FromResult(false);
            }

            _apiKeys[key.Id] = key;
            return Task.FromResult(true);
        }
    }

    Task<IReadOnlyList<ApiKey>> IApiKeyStore.ListAsync(Guid userId, CancellationToken ct)
    {
        lock (_gate)
        {
            IReadOnlyList<ApiKey> list = _apiKeys.Values.Where(k => k.UserId == userId).OrderBy(k => k.CreatedAt).ThenBy(k => k.Id).ToList();
            return Task.FromResult(list);
        }
    }

    public Task<bool> RevokeAsync(Guid userId, Guid id, DateTimeOffset now, CancellationToken ct)
    {
        lock (_gate)
        {
            if (!_apiKeys.TryGetValue(id, out var key) || key.UserId != userId)
            {
                return Task.FromResult(false);
            }

            _apiKeys[id] = key with { RevokedAt = key.RevokedAt ?? now };
            return Task.FromResult(true);
        }
    }

    public Task<ApiKey?> FindByKeyIdAsync(string keyId, CancellationToken ct)
    {
        lock (_gate)
        {
            return Task.FromResult(_apiKeys.Values.FirstOrDefault(k => k.KeyId == keyId));
        }
    }

    // ---------------- outbox đồng bộ subscription ----------------

    public Task<IReadOnlyList<PendingUser>> ReadPendingAsync(int limit, CancellationToken ct)
    {
        lock (_gate)
        {
            IReadOnlyList<PendingUser> pending = _users.Values
                .Where(u => _publishedVersions.GetValueOrDefault(u.Id) < u.Version)
                .OrderBy(u => u.Id)
                .Take(limit)
                .Select(u => new PendingUser(
                    u.Id, u.Email, u.DisplayName, u.Status, u.Version,
                    _subscriptions.Values
                        .Where(s => s.UserId == u.Id)
                        .Select(s => new PendingSubscription(s.RegionId, s.MinSeverity, s.RuleIds, s.Enabled))
                        .ToList()))
                .ToList();
            return Task.FromResult(pending);
        }
    }

    public Task MarkPublishedAsync(Guid userId, long version, CancellationToken ct)
    {
        lock (_gate)
        {
            if (_users.ContainsKey(userId) && _publishedVersions.GetValueOrDefault(userId) < version)
            {
                _publishedVersions[userId] = version;
            }

            return Task.CompletedTask;
        }
    }

    public Task<long> CountPendingAsync(CancellationToken ct)
    {
        lock (_gate)
        {
            return Task.FromResult((long)_users.Values.Count(u => _publishedVersions.GetValueOrDefault(u.Id) < u.Version));
        }
    }

    // ---------------- helpers ----------------

    private UserAccount? Update(Guid id, Func<UserAccount, UserAccount> change)
    {
        lock (_gate)
        {
            if (!_users.TryGetValue(id, out var user))
            {
                return null;
            }

            var updated = change(user);
            _users[id] = updated;
            return updated;
        }
    }

    private int RevokeWhere(Func<RefreshTokenRecord, bool> match, string reason, DateTimeOffset now)
    {
        lock (_gate)
        {
            var targets = _refreshByHash.Where(kv => kv.Value.RevokedAt is null && match(kv.Value)).ToList();
            foreach (var (key, token) in targets)
            {
                _refreshByHash[key] = token with { RevokedAt = now, RevokedReason = reason };
            }

            return targets.Count;
        }
    }
}
