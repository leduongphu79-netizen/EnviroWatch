using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Identity.Api.Domain.Subscriptions;

public sealed record SubscriptionChange(UserSubscription Subscription, bool Created);

/// <summary>
/// Subscription của CHÍNH người gọi (design §7.5, §8). Mọi hàm nhận <c>userId</c> từ token, không bao giờ từ URL hay thân request,
/// nên không có cách nào nêu dữ liệu của người khác.
/// </summary>
public sealed class SubscriptionService
{
    private readonly ISubscriptionStore _store;
    private readonly int _maxPerUser;
    private readonly TimeProvider _time;
    private readonly ILogger<SubscriptionService> _log;

    public SubscriptionService(ISubscriptionStore store, IOptions<IdentityServiceOptions> options, TimeProvider time, ILogger<SubscriptionService> log)
    {
        _store = store;
        _maxPerUser = options.Value.Subscriptions.MaxPerUser;
        _time = time;
        _log = log;
    }

    public Task<IReadOnlyList<UserSubscription>> ListAsync(Guid userId, CancellationToken ct) => _store.ListAsync(userId, ct);

    public async Task<Result<SubscriptionChange>> UpsertAsync(Guid userId, string? region, SubscriptionInput input, CancellationToken ct)
    {
        var (regionError, found) = RegionResolver.Resolve(region);
        if (regionError != IdentityError.None)
        {
            return regionError;
        }

        var (error, valid) = SubscriptionValidator.Validate(input);
        if (error != IdentityError.None)
        {
            return error;
        }

        var outcome = await _store.UpsertAsync(
            userId, found!.Id, valid!.MinSeverity, valid.RuleIds, valid.Enabled, _maxPerUser, _time.GetUtcNow(), ct);

        switch (outcome.Status)
        {
            case UpsertStatus.LimitReached:
                _log.LogInformation("Subscription limit ({Max}) reached for user {UserId}", _maxPerUser, userId);
                return IdentityError.SubscriptionLimitReached;
            case UpsertStatus.UserMissing:
                return IdentityError.Unauthorized;
            default:
                var created = outcome.Status == UpsertStatus.Created;
                _log.LogInformation(
                    "Subscription {SubscriptionId} {Action} for user {UserId} in {Region}",
                    outcome.Subscription!.Id, created ? "created" : "updated", userId, found.Slug);
                return new SubscriptionChange(outcome.Subscription, created);
        }
    }

    public async Task<IdentityError> DeleteAsync(Guid userId, string? region, CancellationToken ct)
    {
        var (regionError, found) = RegionResolver.Resolve(region);
        if (regionError != IdentityError.None)
        {
            return regionError;
        }

        if (!await _store.DeleteAsync(userId, found!.Id, ct))
        {
            return IdentityError.SubscriptionNotFound;
        }

        _log.LogInformation("Subscription of user {UserId} in {Region} deleted", userId, found.Slug);
        return IdentityError.None;
    }
}
