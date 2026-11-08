using System.Security.Cryptography;

namespace EnviroWatch.IntegrationTests;

/// <summary>
/// Bộ ca khóa ký DÙNG CHUNG cho mọi test đối chiếu JWT (Gateway ↔ Identity, Notification ↔ Identity): cả ba bản quy tắc phải gặp đúng cùng dữ liệu. Khóa ngẫu nhiên sinh lúc chạy, không phải bí mật.
/// </summary>
public static class JwtKeyCorpus
{
    public static TheoryData<string> All()
    {
        var data = new TheoryData<string>
        {
            "",
            "   ",
            "\t",
            "REPLACE_WITH_BASE64_OF_48_RANDOM_BYTES",
            "replace_with_base64_of_48_random_bytes",
            "change-me-please-use-a-32-plus-char-key",
            "my-placeholder-key-that-is-definitely-long-enough",
            "ReplaceMeWithARealKeyReplaceMeWithARealKeyReplaceMeWithA",
            "ChangeMeChangeMeChangeMeChangeMeChangeMeChangeMe",
            "exampleexampleexampleexampleexampleexampleexample",
            "@@@@ not base64 at all @@@@ not base64 at all @@@@",
            "QUJD",
        };

        // 31 / 32 byte; 15 / 16 giá trị byte khác nhau; một giá trị lặp; khóa ngẫu nhiên các độ dài.
        data.Add(Convert.ToBase64String(Enumerable.Range(1, 31).Select(i => (byte)i).ToArray()));
        data.Add(Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray()));
        data.Add(Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)(i % 15)).ToArray()));
        data.Add(Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)(i % 16)).ToArray()));
        data.Add(Convert.ToBase64String(Enumerable.Repeat((byte)0x41, 48).ToArray()));
        foreach (var size in new[] { 16, 32, 48, 64 })
        {
            var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(size));
            data.Add(key);
            data.Add("  " + key + "  ");
        }

        return data;
    }
}
