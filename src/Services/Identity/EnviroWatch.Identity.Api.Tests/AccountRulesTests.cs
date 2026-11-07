using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Domain.Security;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>Quy tắc thuần: email, mật khẩu (NIST 800-63B-4), tên hiển thị, che email.</summary>
public class AccountRulesTests
{
    [Theory]
    [InlineData("alice@envirowatch.local", "alice@envirowatch.local")]
    [InlineData("  Alice@EnviroWatch.LOCAL ", "alice@envirowatch.local")]
    [InlineData("first.last+tag@sub.example.com", "first.last+tag@sub.example.com")]
    [InlineData("o'brien@x.test", "o'brien@x.test")]
    // Trim cắt cả xuống dòng ở hai đầu: giá trị lưu vẫn sạch. Xuống dòng ở GIỮA thì bị từ chối (ca không hợp lệ).
    [InlineData(" a@x.test\r\n", "a@x.test")]
    public void Valid_emails_are_trimmed_and_lowercased(string input, string expected)
    {
        Assert.True(EmailAddressRules.TryNormalize(input, out var normalized));
        Assert.Equal(expected, normalized);
    }

    public static TheoryData<string?> InvalidEmails => new()
    {
        null, "", "   ", "plainaddress", "@x.test", "a@", "a@@x.test", "a@b@x.test", "a b@x.test", "a@x .test",
        "<a@x.test>", "a@x.test>", "\"quoted\"@x.test", "a(comment)@x.test", "a,b@x.test", "a;b@x.test", "a\\b@x.test",
        "a@[127.0.0.1]", "a@localhost", "a@x.123", "a@-x.test", "a@x-.test", "a@x..test", ".a@x.test", "a.@x.test", "a..b@x.test",
        "a\r\n@x.test", "a\u0000@x.test", "ngườidùng@x.test", "a@ví-dụ.vn", "a@x\n.test",
        new string('a', 65) + "@x.test", "a@" + new string('b', 250) + ".test",
    };

    [Theory]
    [MemberData(nameof(InvalidEmails))]
    public void Invalid_emails_are_rejected(string? input)
    {
        Assert.False(EmailAddressRules.TryNormalize(input, out _));
    }

    [Fact]
    public void Lookup_normalization_never_fails_and_is_bounded()
    {
        Assert.Equal("", EmailAddressRules.NormalizeForLookup(null));
        Assert.Equal("a b@x", EmailAddressRules.NormalizeForLookup("  A B@X "));
        Assert.Equal(320, EmailAddressRules.NormalizeForLookup(new string('a', 5000)).Length);
    }

    [Theory]
    [InlineData(14, false)]
    [InlineData(15, true)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public void Password_length_is_15_to_128_runes(int length, bool ok)
    {
        // Bước 7 (nguyên tố cùng 26) để không trùng chuỗi "abcdef..." trong danh sách cấm.
        var password = string.Concat(Enumerable.Range(0, length).Select(i => (char)('a' + (i * 7 % 26))));
        Assert.True(PasswordPolicy.TryPrepare(password, out var prepared));
        Assert.Equal(ok, PasswordPolicy.IsAcceptable(prepared, "user@x.test"));
    }

    [Fact]
    public void Length_counts_runes_not_bytes_or_utf16_units()
    {
        // 15 emoji = 30 code unit UTF-16 = 60 byte UTF-8, nhưng là 15 ký tự.
        var emoji = string.Concat(Enumerable.Range(0, 15).Select(i => char.ConvertFromUtf32(0x1F600 + i)));
        Assert.Equal(30, emoji.Length);
        Assert.True(PasswordPolicy.TryPrepare(emoji, out var prepared));
        Assert.True(PasswordPolicy.IsAcceptable(prepared, "user@x.test"));

        // 128 ký tự tiếng Việt có dấu (≈ 3 byte mỗi ký tự) vẫn hợp lệ: KHÔNG giới hạn theo 72 byte.
        var vietnamese = string.Concat(Enumerable.Repeat("ữệởắ", 32));
        Assert.True(PasswordPolicy.TryPrepare(vietnamese, out var vn));
        Assert.True(PasswordPolicy.IsAcceptable(vn, "user@x.test"));
    }

    [Theory]
    [InlineData("contains a tab\there ok")]
    [InlineData("contains newline\n here")]
    [InlineData("contains nul \u0000 char")]
    [InlineData("contains del \u007f char")]
    public void Control_characters_are_rejected(string password)
    {
        Assert.False(PasswordPolicy.TryPrepare(password, out _));
    }

    [Fact]
    public void Lone_surrogate_is_rejected_without_throwing()
    {
        Assert.False(PasswordPolicy.TryPrepare("abcdefghijklmnop\uD800", out _));
        Assert.False(PasswordPolicy.TryPrepare(null, out _));
        Assert.False(PasswordPolicy.TryPrepare("", out _));
    }

    [Fact]
    public void Spaces_are_kept_not_trimmed()
    {
        Assert.True(PasswordPolicy.TryPrepare("  leading and trailing  ", out var prepared));
        Assert.Equal("  leading and trailing  ", prepared);
    }

    [Theory]
    [InlineData("passwordpassword")]
    [InlineData("PASSWORDPASSWORD")]
    [InlineData("123456789012345")]
    [InlineData("aaaaaaaaaaaaaaaaaaaa")]
    [InlineData("abababababababababab")]
    [InlineData("abcabcabcabcabcabc")]
    public void Common_and_repetitive_passwords_are_rejected(string password)
    {
        Assert.True(PasswordPolicy.TryPrepare(password, out var prepared));
        Assert.False(PasswordPolicy.IsAcceptable(prepared, "user@x.test"));
    }

    [Fact]
    public void Password_equal_to_email_or_local_part_is_rejected()
    {
        const string email = "averylonglocalpart@x.test";
        Assert.False(PasswordPolicy.IsAcceptable("averylonglocalpart", email));
        Assert.False(PasswordPolicy.IsAcceptable("AVERYLONGLOCALPART@X.TEST", email));
        Assert.True(PasswordPolicy.IsAcceptable("averylonglocalpart and more", email));
    }

    [Theory]
    [InlineData("Alice", "Alice")]
    [InlineData("  Nguyễn Văn An  ", "Nguyễn Văn An")]
    public void Display_name_is_trimmed(string raw, string expected)
    {
        Assert.True(TextRules.TryNormalizeDisplayName(raw, out var name));
        Assert.Equal(expected, name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Line\r\nBreak")]
    [InlineData("Tab\tName")]
    [InlineData("Zero\u200Bwidth")]
    [InlineData("Bidi\u202Eoverride")]
    [InlineData("Line\u2028separator")]
    public void Display_name_with_control_or_format_characters_is_rejected(string? raw)
    {
        Assert.False(TextRules.TryNormalizeDisplayName(raw, out _));
    }

    [Fact]
    public void Display_name_is_at_most_100_runes()
    {
        Assert.True(TextRules.TryNormalizeDisplayName(new string('n', 100), out _));
        Assert.False(TextRules.TryNormalizeDisplayName(new string('n', 101), out _));
    }

    [Theory]
    [InlineData("alice@envirowatch.local", "a***@envirowatch.local")]
    [InlineData("b@x.test", "*@x.test")]
    [InlineData("not-an-email", "***")]
    [InlineData("@x.test", "***")]
    [InlineData("a@", "***")]
    [InlineData(null, "***")]
    public void Email_mask_follows_the_notification_convention(string? input, string expected)
    {
        Assert.Equal(expected, EmailMask.Mask(input));
    }
}
