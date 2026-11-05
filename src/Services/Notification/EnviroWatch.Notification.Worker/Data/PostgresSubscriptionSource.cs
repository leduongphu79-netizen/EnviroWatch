using EnviroWatch.Notification.Worker.Domain;
using Npgsql;

namespace EnviroWatch.Notification.Worker.Data;

/// <summary>Đọc bảng <c>subscriptions</c> cục bộ. Không quan tâm dòng do seed hay Identity ghi.</summary>
public sealed class PostgresSubscriptionSource : ISubscriptionSource
{
    private readonly NpgsqlDataSource _db;

    public PostgresSubscriptionSource(NpgsqlDataSource db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<Subscription>> GetEnabledForRegionAsync(Guid regionId, CancellationToken ct)
    {
        await using var cmd = _db.CreateCommand(
            """
            SELECT id, user_id, email, display_name, region_id, min_severity, rule_ids, enabled
            FROM subscriptions
            WHERE region_id = @region AND enabled
            ORDER BY created_at, id
            """);
        cmd.Parameters.AddWithValue("region", regionId);

        var result = new List<Subscription>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(new Subscription(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetGuid(4),
                reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetFieldValue<Guid[]>(6),
                reader.GetBoolean(7)));
        }

        return result;
    }
}
