using System.Diagnostics;
using System.Text;
using EnviroWatch.Identity.Api.Domain.Accounts;
using EnviroWatch.Identity.Api.Hosting.Security;
using Microsoft.Extensions.Options;
using Xunit.Abstractions;
using BC = BCrypt.Net.BCrypt;

namespace EnviroWatch.Identity.Api.Tests;

/// <summary>
/// BCrypt.Net-Next 4.0.3 THẬT (không giả). Kiểm chứng hành vi tiền băm SHA-384 của bản Enhanced (quyết định câu 6, §18): nếu thư viện
/// không như tài liệu thì các test này đỏ và Bước 2 phải DỪNG.
/// </summary>
public class PasswordHasherTests
{
    private readonly ITestOutputHelper _output;

    public PasswordHasherTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static BCryptPasswordHasher Hasher(int workFactor) =>
        new(Options.Create(new IdentityServiceOptions { Password = new PasswordOptions { WorkFactor = workFactor } }));

    [Fact]
    public void Hash_uses_the_configured_work_factor_12()
    {
        var hash = Hasher(12).Hash(TestPassword());

        Assert.Matches(@"^\$2[aby]\$12\$", hash);
        Assert.Equal(12, BC.InterrogateHash(hash).WorkFactor is var wf ? int.Parse(wf) : 0);
    }

    [Fact]
    public void Passwords_identical_for_80_characters_but_different_after_do_not_verify_against_each_other()
    {
        var prefix = new string('x', 40) + "0123456789abcdefghijklmnopqrstuvwxyzABCD"; // 80 ký tự ASCII = 80 byte > 72
        var first = prefix + "-tail-one";
        var second = prefix + "-tail-two";
        Assert.Equal(80, prefix.Length);

        // Chứng minh hiểm họa có thật: BCrypt THUẦN chỉ dùng 72 byte đầu nên coi hai mật khẩu là một.
        var plain = BC.HashPassword(first, 10);
        Assert.True(BC.Verify(second, plain));

        // Bản Enhanced (tiền băm SHA-384) phân biệt được.
        var hasher = Hasher(10);
        var hash = hasher.Hash(first);
        Assert.True(hasher.Verify(first, hash));
        Assert.False(hasher.Verify(second, hash));
    }

    [Fact]
    public void Vietnamese_password_of_60_characters_registers_and_verifies()
    {
        var password = "Mật khẩu tiếng Việt có dấu đầy đủ: người dùng ở Hà Nội ơi!!!"; // 60 ký tự
        Assert.Equal(60, password.EnumerateRunes().Count());
        Assert.True(Encoding.UTF8.GetByteCount(password) > 72, "ca test phải vượt 72 byte mới có ý nghĩa");

        Assert.True(PasswordPolicy.TryPrepare(password, out var prepared));
        Assert.True(PasswordPolicy.IsAcceptable(prepared, "user@x.test"));

        var hasher = Hasher(10);
        var hash = hasher.Hash(prepared);
        Assert.True(hasher.Verify(prepared, hash));

        // Đổi ký tự cuối (sau byte 72) → không khớp.
        Assert.True(PasswordPolicy.TryPrepare(password[..^1] + "?", out var changed));
        Assert.False(hasher.Verify(changed, hash));
    }

    [Fact]
    public void Composed_and_decomposed_forms_verify_after_NFC()
    {
        var composed = "Thành phố Hồ Chí Minh mưa to"; // dựng sẵn
        var decomposed = composed.Normalize(NormalizationForm.FormD); // tổ hợp (dấu tách rời)
        Assert.NotEqual(composed, decomposed);

        Assert.True(PasswordPolicy.TryPrepare(composed, out var a));
        Assert.True(PasswordPolicy.TryPrepare(decomposed, out var b));
        Assert.Equal(a, b);

        var hasher = Hasher(10);
        Assert.True(hasher.Verify(b, hasher.Hash(a)));
    }

    [Fact]
    public void Missing_hash_runs_against_the_dummy_hash_and_returns_false()
    {
        Assert.False(Hasher(10).Verify(TestPassword(), null));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-hash")]
    [InlineData("$2a$10$tooshort")]
    public void Corrupt_hash_returns_false_instead_of_throwing(string hash)
    {
        Assert.False(Hasher(10).Verify(TestPassword(), hash));
    }

    [Fact]
    public void Plain_bcrypt_hash_is_not_accepted_by_the_enhanced_verifier()
    {
        // Mọi hash trong identity_db là bản Enhanced; hash BCrypt thuần (ví dụ ai đó tự UPDATE bằng công cụ khác) không khớp.
        Assert.False(Hasher(10).Verify(TestPassword(), BC.HashPassword(TestPassword(), 10)));
    }

    [Fact]
    public void Hash_below_the_configured_work_factor_needs_rehash()
    {
        var old = Hasher(10).Hash(TestPassword());
        Assert.True(Hasher(12).NeedsRehash(old));
        Assert.False(Hasher(10).NeedsRehash(old));
    }

    /// <summary>Đo thật (yêu cầu §18). Ngưỡng 2 s chỉ để bắt lỗi cấu hình thô; con số báo cáo đọc từ output.</summary>
    [Fact]
    public void Measure_work_factor_12_enhanced_hash_and_verify()
    {
        var hasher = Hasher(12);
        var password = TestPassword();
        hasher.Hash(password); // làm nóng JIT

        var hashTimes = new List<double>();
        var verifyTimes = new List<double>();
        string hash = string.Empty;
        for (var i = 0; i < 7; i++)
        {
            var sw = Stopwatch.StartNew();
            hash = hasher.Hash(password);
            hashTimes.Add(sw.Elapsed.TotalMilliseconds);

            sw.Restart();
            Assert.True(hasher.Verify(password, hash));
            verifyTimes.Add(sw.Elapsed.TotalMilliseconds);
        }

        var hashMedian = hashTimes.Order().ElementAt(3);
        var verifyMedian = verifyTimes.Order().ElementAt(3);
        _output.WriteLine($"BCRYPT-MEASURE wf=12 enhanced: hash median {hashMedian:F0} ms (min {hashTimes.Min():F0}, max {hashTimes.Max():F0}); " +
                          $"verify median {verifyMedian:F0} ms (min {verifyTimes.Min():F0}, max {verifyTimes.Max():F0}); cores={Environment.ProcessorCount}");
        Assert.True(hashMedian < 2000);
    }

    private static string TestPassword() => "a perfectly ordinary test phrase";
}
