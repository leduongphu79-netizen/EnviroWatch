using System.Buffers.Text;
using System.Globalization;
using System.Text;

namespace EnviroWatch.Notification.Worker.Domain.Inbox;

/// <summary>
/// Vị trí trong danh sách (design §1.1): khóa <c>(created_at, id)</c> của dòng cuối trang trước. Chuỗi mờ, không ký: nó chỉ là một VỊ TRÍ, còn <c>user_id</c> luôn
/// từ token và nằm trong <c>WHERE</c>, nên con trỏ giả không bao giờ lộ dòng của người khác.
/// </summary>
public readonly record struct InboxCursor(DateTimeOffset CreatedAt, Guid Id)
{
    public const int MaxLength = 100;

    private const string Version = "v1";
    private const long TicksPerMicrosecond = 10;

    private static readonly long MaxMicros = (DateTimeOffset.MaxValue.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / TicksPerMicrosecond;

    public string Encode()
    {
        var micros = (CreatedAt.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / TicksPerMicrosecond;
        return Base64Url.EncodeToString(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{Version}.{micros}.{Id:N}")));
    }

    /// <summary>Parse chặt: chỉ nhận đúng chuỗi mà <see cref="Encode"/> sinh ra (so lại bản mã hóa), mọi thứ khác là sai.</summary>
    public static bool TryParse(string? text, out InboxCursor cursor)
    {
        cursor = default;
        if (string.IsNullOrEmpty(text) || text.Length > MaxLength || !Base64Url.IsValid(text))
        {
            return false;
        }

        var parts = Encoding.ASCII.GetString(Base64Url.DecodeFromChars(text)).Split('.');
        if (parts.Length != 3
            || parts[0] != Version
            || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var micros)
            || micros > MaxMicros
            || !Guid.TryParseExact(parts[2], "N", out var id))
        {
            return false;
        }

        var candidate = new InboxCursor(new DateTimeOffset(DateTimeOffset.UnixEpoch.UtcTicks + (micros * TicksPerMicrosecond), TimeSpan.Zero), id);
        if (!string.Equals(candidate.Encode(), text, StringComparison.Ordinal))
        {
            return false;
        }

        cursor = candidate;
        return true;
    }
}
