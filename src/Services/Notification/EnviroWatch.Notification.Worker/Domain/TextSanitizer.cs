using System.Globalization;
using System.Text;

namespace EnviroWatch.Notification.Worker.Domain;

/// <summary>
/// Làm sạch chuỗi tự do lấy từ event trước khi đưa vào email / DB / log.
/// </summary>
/// <remarks>
/// Bỏ mọi ký tự điều khiển (Cc: CR, LF, TAB, NUL...), ký tự định dạng (Cf: zero-width, bidi override
/// U+202E...) và dấu ngắt dòng/đoạn Unicode (U+2028/U+2029); gộp khoảng trắng liên tiếp thành một dấu
/// cách; cắt độ dài. Đây là lớp chặn của chính service — escape HTML làm riêng ở <see cref="EmailRenderer"/>
/// và MimeKit tự encode header (kiểm chứng bằng <c>MimeSafetyTests</c>).
/// </remarks>
public static class TextSanitizer
{
    public static string Clean(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(Math.Min(value.Length, maxLength + 1));
        var pendingSpace = false;

        foreach (var rune in value.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            var isSeparator = Rune.IsWhiteSpace(rune)
                || category is UnicodeCategory.Control
                    or UnicodeCategory.Format
                    or UnicodeCategory.LineSeparator
                    or UnicodeCategory.ParagraphSeparator
                    or UnicodeCategory.Surrogate
                    or UnicodeCategory.PrivateUse
                    or UnicodeCategory.OtherNotAssigned;

            if (isSeparator)
            {
                pendingSpace = sb.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                sb.Append(' ');
                pendingSpace = false;
            }

            sb.Append(rune.ToString());

            if (sb.Length > maxLength)
            {
                break;
            }
        }

        if (sb.Length <= maxLength)
        {
            return sb.ToString();
        }

        var cut = maxLength;
        if (cut > 0 && char.IsHighSurrogate(sb[cut - 1]))
        {
            cut--;
        }

        return sb.ToString(0, cut).TrimEnd() + "…";
    }

    /// <summary>Phiên bản ngắn để chèn giá trị rác vào message log mà không chèn được dòng log giả.</summary>
    public static string ForLog(string? value) => value is null ? "(null)" : Clean(value, 64);
}
