using System.Buffers;
using System.Text;

namespace EnviroWatch.Identity.Api.Domain.Accounts;

/// <summary>
/// Chính sách mật khẩu theo NIST SP 800-63B-4 (design §4, quyết định câu 6 ở §18): 15..128 ký tự (đếm theo
/// <see cref="Rune"/>), không luật thành phần, chuẩn hóa NFC, cấm ký tự điều khiển, chặn danh sách nhỏ mật khẩu phổ biến.
/// </summary>
/// <remarks>
/// KHÔNG có giới hạn theo byte: BCrypt chỉ dùng 72 byte đầu, nhưng hasher tiền băm SHA-384 (<c>EnhancedHashPassword</c>)
/// nên toàn bộ mật khẩu đều có tác dụng. Người dùng gõ tiếng Việt có dấu (2–3 byte mỗi ký tự) vì vậy không bị thiệt.
/// </remarks>
public static class PasswordPolicy
{
    public const int MinRunes = 15;
    public const int MaxRunes = 128;

    /// <summary>Chặn sớm input khổng lồ trước cả khi đếm rune (4 code unit UTF-16 đã dư cho mỗi ký tự).</summary>
    private const int MaxUtf16Length = MaxRunes * 4;

    private const int MinDistinctRunes = 4;

    // Danh sách nhỏ, KHÔNG đầy đủ (design §4): chỉ chặn những thứ hiển nhiên dài ≥ 15 ký tự.
    private static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        "123456789012345", "1234567890123456", "12345678901234567890", "098765432109876",
        "passwordpassword", "password1234567", "password12345678", "passwordpassword1", "mypassword12345",
        "qwertyuiopasdfg", "qwertyuiopasdfgh", "qwertyuiopasdfghjkl", "qwertyuiop123456", "1q2w3e4r5t6y7u8i",
        "1qaz2wsx3edc4rfv", "abcdefghijklmno", "abcdefghijklmnop", "abcdefghijklmnopqrstuvwxyz", "iloveyouiloveyou",
        "letmeinletmein1", "welcome12345678", "administrator123", "envirowatch1234", "envirowatch12345",
        "envirowatchpassword", "matkhau123456789", "matkhaucuatoi123",
    };

    /// <summary>
    /// Bước chung cho đăng ký, đổi mật khẩu VÀ đăng nhập: kiểm UTF-16 hợp lệ, không ký tự điều khiển, rồi NFC.
    /// Đăng nhập cũng phải NFC, nếu không mật khẩu tiếng Việt gõ bằng bộ gõ tổ hợp sẽ không khớp bản đã đăng ký.
    /// Không trim: khoảng trắng là một phần của mật khẩu.
    /// </summary>
    public static bool TryPrepare(string? raw, out string prepared)
    {
        prepared = string.Empty;
        if (string.IsNullOrEmpty(raw) || raw.Length > MaxUtf16Length)
        {
            return false;
        }

        // string.Normalize ném ngoại lệ với surrogate lẻ, nên phải kiểm trước.
        var span = raw.AsSpan();
        while (!span.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(span, out var rune, out var consumed) != OperationStatus.Done || Rune.IsControl(rune))
            {
                return false;
            }

            span = span[consumed..];
        }

        prepared = raw.Normalize(NormalizationForm.FormC);
        return true;
    }

    /// <summary>Kiểm mật khẩu MỚI (đăng ký, đổi mật khẩu). <paramref name="prepared"/> phải đã qua <see cref="TryPrepare"/>.</summary>
    public static bool IsAcceptable(string prepared, string normalizedEmail)
    {
        var runes = prepared.EnumerateRunes().ToArray();
        if (runes.Length is < MinRunes or > MaxRunes)
        {
            return false;
        }

        // NIST: chặn chuỗi lặp — "aaaaaaaaaaaaaaa", "abababababababab".
        if (runes.Distinct().Count() < MinDistinctRunes)
        {
            return false;
        }

        if (Common.Contains(prepared))
        {
            return false;
        }

        // NIST: chặn từ theo ngữ cảnh — chính email hoặc phần trước '@'.
        var at = normalizedEmail.IndexOf('@');
        var local = at > 0 ? normalizedEmail[..at] : normalizedEmail;
        return !string.Equals(prepared, normalizedEmail, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(prepared, local, StringComparison.OrdinalIgnoreCase);
    }
}
