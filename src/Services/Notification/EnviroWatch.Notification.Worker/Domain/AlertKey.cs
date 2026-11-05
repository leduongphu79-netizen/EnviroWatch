namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Khóa chống gửi trùng: một ĐỢT cảnh báo = (RuleId, RegionId, Since).
/// </summary>
/// <remarks>
/// Alert Service gán <c>Timestamp = alert.Since</c> (thời điểm bắt đầu đợt), nên mọi bản sao của cùng
/// một đợt — MassTransit giao lại, consumer retry, publish lại thủ công — có cùng khóa; đợt mới
/// (resolve rồi raise lại) có Since mới. <c>MessageId</c> không dùng được vì đổi mỗi lần publish.
/// <para><see cref="Since"/> được chuẩn hóa về UTC và cắt về micro giây, vì <c>timestamptz</c> của
/// Postgres chỉ lưu tới micro giây — nếu không, khóa trong C# lệch với khóa đọc từ DB.</para>
/// </remarks>
public sealed record AlertKey
{
    private AlertKey(Guid ruleId, Guid regionId, DateTimeOffset since)
    {
        RuleId = ruleId;
        RegionId = regionId;
        Since = since;
    }

    public Guid RuleId { get; }

    public Guid RegionId { get; }

    /// <summary>UTC, độ chính xác micro giây.</summary>
    public DateTimeOffset Since { get; }

    public static AlertKey Create(Guid ruleId, Guid regionId, DateTimeOffset timestamp) =>
        new(ruleId, regionId, Normalize(timestamp));

    public static DateTimeOffset Normalize(DateTimeOffset timestamp)
    {
        var utcTicks = timestamp.UtcTicks;
        return new DateTimeOffset(utcTicks - (utcTicks % 10), TimeSpan.Zero);
    }

    public override string ToString() => $"{RuleId}/{RegionId}/{Since:O}";
}
