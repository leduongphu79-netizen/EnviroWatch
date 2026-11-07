namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>Chọn độ rộng bucket cho <c>history</c> và căn đầu bucket (design §4.5).</summary>
public static class BucketPlanner
{
    public const int MaxPoints = 200;

    /// <summary>
    /// Gốc căn bucket — PHẢI trùng gốc dùng trong <c>date_bin(..., TIMESTAMPTZ '2000-01-01 00:00:00+00')</c> của
    /// <c>PostgresReadingStore</c>. Mọi độ rộng trong thang đều chia hết 24 giờ nên mọi nửa đêm UTC cho cùng ranh giới.
    /// </summary>
    public static readonly DateTimeOffset Origin = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static IReadOnlyList<TimeSpan> Ladder { get; } =
    [
        TimeSpan.FromMinutes(15),
        TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(1),
        TimeSpan.FromHours(3),
        TimeSpan.FromHours(6),
    ];

    /// <summary>
    /// Bậc nhỏ nhất mà số bucket chạm tới không quá <see cref="MaxPoints"/>. Cửa sổ không căn theo bucket nên
    /// chạm tối đa <c>ceil(hours / width) + 1</c> bucket (bucket dở dang ở hai đầu).
    /// </summary>
    public static TimeSpan ChooseWidth(int hours)
    {
        var window = TimeSpan.FromHours(hours);
        foreach (var width in Ladder)
        {
            if (MaxBucketCount(window, width) <= MaxPoints)
            {
                return width;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(hours), hours, "Không bậc nào trong thang đủ rộng cho cửa sổ này.");
    }

    public static long MaxBucketCount(TimeSpan window, TimeSpan width) =>
        (long)Math.Ceiling(window.Ticks / (double)width.Ticks) + 1;

    /// <summary>Đầu bucket chứa <paramref name="t"/> — cùng kết quả với <c>date_bin</c> (floor, kể cả trước gốc).</summary>
    public static DateTimeOffset Floor(DateTimeOffset t, TimeSpan width)
    {
        var offset = t.UtcTicks - Origin.UtcTicks;

        // Chia nguyên của C# làm tròn về 0; date_bin làm tròn xuống (floor) — khác nhau với thời điểm trước gốc.
        var remainder = offset % width.Ticks;
        if (remainder < 0)
        {
            remainder += width.Ticks;
        }

        return new DateTimeOffset(t.UtcTicks - remainder, TimeSpan.Zero);
    }

    /// <summary>ISO 8601 cho trường <c>bucket</c> của phản hồi (<c>PT15M</c>, <c>PT1H</c>, <c>PT6H</c>).</summary>
    public static string ToIso(TimeSpan width) =>
        width.TotalHours >= 1 && width.Minutes == 0 ? $"PT{(int)width.TotalHours}H" : $"PT{(int)width.TotalMinutes}M";
}
