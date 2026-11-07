using System.Buffers;
using System.Globalization;
using System.Text;

namespace EnviroWatch.Identity.Api.Domain.Accounts;

/// <summary>
/// Tên hiển thị: bắt buộc, 1..100 ký tự sau khi trim + NFC (khớp <c>EmailRenderer.MaxNameLength</c> = 100 của Notification).
/// TỪ CHỐI (không lặng lẽ làm sạch) ký tự điều khiển / định dạng / xuống dòng, vì tên này sẽ vào lời chào của mail ở Phase 2
/// và vào màn hình admin: người dùng phải thấy đúng cái được lưu.
/// </summary>
public static class TextRules
{
    public const int MaxDisplayNameRunes = 100;
    public const int MaxReasonRunes = 200;

    public static bool TryNormalizeDisplayName(string? raw, out string name) => TryNormalize(raw, MaxDisplayNameRunes, out name);

    /// <summary>Lý do vô hiệu hóa của admin: cùng quy tắc, tối đa 200 ký tự.</summary>
    public static bool TryNormalizeReason(string? raw, out string reason) => TryNormalize(raw, MaxReasonRunes, out reason);

    private static bool TryNormalize(string? raw, int maxRunes, out string value)
    {
        value = string.Empty;
        if (raw is null || raw.Length > maxRunes * 4)
        {
            return false;
        }

        var span = raw.AsSpan();
        while (!span.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(span, out var rune, out var consumed) != OperationStatus.Done || IsForbidden(rune))
            {
                return false;
            }

            span = span[consumed..];
        }

        var normalized = raw.Trim().Normalize(NormalizationForm.FormC);
        var count = normalized.EnumerateRunes().Count();
        if (count < 1 || count > maxRunes)
        {
            return false;
        }

        value = normalized;
        return true;
    }

    private static bool IsForbidden(Rune rune) => Rune.GetUnicodeCategory(rune) is
        UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or
        UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse or UnicodeCategory.Surrogate or
        UnicodeCategory.OtherNotAssigned;
}
