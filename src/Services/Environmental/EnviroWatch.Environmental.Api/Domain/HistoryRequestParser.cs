using System.Globalization;

namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>
/// Validate tham số <c>history</c> từ chuỗi thô. Nhận chuỗi (không bind <c>int</c>) để mọi lỗi đi qua cùng một
/// định dạng ProblemDetails của dự án — design §4.5.
/// </summary>
public static class HistoryRequestParser
{
    public const int MinHours = 1;
    public const int MaxHours = 720;
    public const int DefaultHours = 24;

    /// <param name="metric">null = không truyền (lỗi: metric bắt buộc).</param>
    /// <param name="hours">null = không truyền (mặc định 24). Chuỗi rỗng (<c>hours=</c>) là lỗi.</param>
    public static (HistoryRequest? Request, HistoryRequestError Error) Parse(string? metric, string? hours)
    {
        var def = MetricDefinitions.Find(metric);
        if (def is null)
        {
            return (null, HistoryRequestError.InvalidMetric);
        }

        var h = DefaultHours;
        if (hours is not null)
        {
            // NumberStyles.None: không dấu, không khoảng trắng, không phần thập phân — "1.5", "+5", " 5" đều lỗi.
            if (!int.TryParse(hours, NumberStyles.None, CultureInfo.InvariantCulture, out h)
                || h < MinHours || h > MaxHours)
            {
                return (null, HistoryRequestError.InvalidHours);
            }
        }

        return (new HistoryRequest(def, h), HistoryRequestError.None);
    }
}
