using System.Globalization;
using System.Net;
using System.Text;

namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Dựng tiêu đề và thân email (tiếng Anh) từ một <see cref="AlertNotice"/> đã kiểm tra.
/// </summary>
/// <remarks>
/// <list type="bullet">
///   <item>Subject chỉ ghép từ giá trị tin cậy (severity đã whitelist, tên luật từ bảng, tên vùng từ
///   RegionCatalog) và vẫn qua <see cref="TextSanitizer"/> lần nữa.</item>
///   <item>Bản HTML: MỌI giá trị chèn vào đều qua <see cref="WebUtility.HtmlEncode"/>. Không ảnh, không
///   link ngoài, không script.</item>
///   <item>Thời điểm luôn là UTC (RegionCatalog không có múi giờ — quyết định câu 5).</item>
///   <item>Không nhúng user_id, RegionId, RuleId, MessageId; chỉ có id thông báo làm mã tham chiếu.</item>
/// </list>
/// </remarks>
public static class EmailRenderer
{
    public const int MaxSubjectLength = 200;
    public const int MaxNameLength = 100;

    public static string Subject(AlertNotice notice) =>
        TextSanitizer.Clean(
            $"[EnviroWatch] {AlertSeverity.Label(notice.Severity)}: {notice.RuleName} in {notice.Region.Name}",
            MaxSubjectLength);

    public static string FormatSince(DateTimeOffset since) =>
        since.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    /// <summary>Thân thông báo in-app (không lời chào / chân thư) — lưu vào <c>notifications.body</c>.</summary>
    public static string InAppBody(AlertNotice notice)
    {
        var sb = new StringBuilder();
        AppendCore(sb, notice);
        return sb.ToString().TrimEnd();
    }

    public static RenderedEmail Render(AlertNotice notice, string recipientName, Guid notificationId)
    {
        var name = TextSanitizer.Clean(recipientName, MaxNameLength);
        var greeting = name.Length == 0 ? "Hello," : $"Hello {name},";

        var text = new StringBuilder();
        text.Append(greeting).Append("\n\n");
        AppendCore(text, notice);
        text.Append('\n');
        text.Append("You are receiving this because you subscribed to EnviroWatch alerts for ")
            .Append(notice.Region.Name).Append(".\n");
        text.Append("Reference: ").Append(notificationId.ToString("D")).Append('\n');

        return new RenderedEmail(Subject(notice), text.ToString(), Html(notice, greeting, notificationId));
    }

    private static void AppendCore(StringBuilder sb, AlertNotice notice)
    {
        sb.Append(notice.RuleName).Append(" has been detected in ")
            .Append(notice.Region.Name).Append(", ").Append(notice.Region.Country).Append(".\n\n");
        sb.Append("  Severity:  ").Append(AlertSeverity.Title(notice.Severity)).Append('\n');
        sb.Append("  Since:     ").Append(FormatSince(notice.Key.Since)).Append('\n');

        if (notice.Kind == AlertKind.Single)
        {
            var c = notice.Conditions[0];
            sb.Append("  Reading:   ").Append(MetricDisplay.FormatCondition(c.Metric, c.Value, c.Comparator, c.Threshold)).Append('\n');
        }
        else
        {
            sb.Append("  Conditions (all met at the same time):\n");
            foreach (var c in notice.Conditions)
            {
                sb.Append("    - ").Append(MetricDisplay.FormatCondition(c.Metric, c.Value, c.Comparator, c.Threshold)).Append('\n');
            }
        }

        if (notice.Advice.Length > 0)
        {
            sb.Append('\n').Append("What to do: ").Append(notice.Advice).Append('\n');
        }
    }

    private static string Html(AlertNotice notice, string greeting, Guid notificationId)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);

        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>")
            .Append(E(Subject(notice))).Append("</title></head><body style=\"font-family:Arial,sans-serif\">");
        sb.Append("<p>").Append(E(greeting)).Append("</p>");
        sb.Append("<p><strong>").Append(E(notice.RuleName)).Append("</strong> has been detected in ")
            .Append(E(notice.Region.Name)).Append(", ").Append(E(notice.Region.Country)).Append(".</p>");
        sb.Append("<table cellpadding=\"4\">");
        sb.Append("<tr><td>Severity</td><td>").Append(E(AlertSeverity.Title(notice.Severity))).Append("</td></tr>");
        sb.Append("<tr><td>Since</td><td>").Append(E(FormatSince(notice.Key.Since))).Append("</td></tr>");
        sb.Append("</table>");

        sb.Append(notice.Kind == AlertKind.Single ? "<p>Reading:</p><ul>" : "<p>Conditions (all met at the same time):</p><ul>");
        foreach (var c in notice.Conditions)
        {
            sb.Append("<li>").Append(E(MetricDisplay.FormatCondition(c.Metric, c.Value, c.Comparator, c.Threshold))).Append("</li>");
        }

        sb.Append("</ul>");

        if (notice.Advice.Length > 0)
        {
            sb.Append("<p><strong>What to do:</strong> ").Append(E(notice.Advice)).Append("</p>");
        }

        sb.Append("<p style=\"color:#666;font-size:12px\">You are receiving this because you subscribed to EnviroWatch alerts for ")
            .Append(E(notice.Region.Name)).Append(".<br>Reference: ").Append(E(notificationId.ToString("D"))).Append("</p>");
        sb.Append("</body></html>");
        return sb.ToString();
    }
}
