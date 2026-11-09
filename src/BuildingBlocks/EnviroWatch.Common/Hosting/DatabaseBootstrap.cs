using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace EnviroWatch.Common.Hosting;

/// <summary>
/// Bootstrap database lúc khởi động. Lỗi thành đúng MỘT dòng Critical rồi trả <c>false</c> để Program thoát mã 1.
/// Để ngoại lệ lọt ra khỏi Main thì runtime in stack trace, tiến trình (PID 1 trong container) chết bằng tín hiệu 11
/// và WSL ghi một dump khoảng 140 MB; <c>restart: on-failure</c> sẽ nhân số dump lên (docs/system-test-plan.md §5.10).
/// </summary>
public static partial class DatabaseBootstrap
{
    private const int MaxReasonLength = 300;

    public static async Task<bool> TryRunAsync(Func<CancellationToken, Task> bootstrap, string connectionString, ILogger logger, CancellationToken ct = default)
    {
        try
        {
            await bootstrap(ct);
            return true;
        }
        catch (Exception ex)
        {
            // Không truyền ex vào logger: sink sẽ in cả stack trace.
            logger.LogCritical("Startup refused, database bootstrap failed: {Reason}", Describe(ex, connectionString));
            return false;
        }
    }

    /// <summary>Nguyên nhân gốc (EF bọc lỗi kết nối trong một thông báo chung), đã che và gói trên một dòng.</summary>
    public static string Describe(Exception ex, string connectionString)
    {
        var root = ex;
        while (root.InnerException is not null)
        {
            root = root.InnerException;
        }

        return Redact($"{root.GetType().Name}: {root.Message}", connectionString);
    }

    /// <summary>Che chuỗi kết nối, giá trị mật khẩu của nó, và mọi cặp <c>password=…</c> khác; không có giá trị nào được giữ nguyên.</summary>
    public static string Redact(string text, string connectionString)
    {
        var result = string.IsNullOrEmpty(connectionString) ? text : text.Replace(connectionString, "***", StringComparison.Ordinal);

        foreach (var password in PasswordsIn(connectionString))
        {
            result = result.Replace(password, "***", StringComparison.Ordinal);
        }

        result = PasswordPair().Replace(result, "$1=***");
        result = ControlCharacters().Replace(result, " ").Trim();
        return result.Length <= MaxReasonLength ? result : result[..MaxReasonLength];
    }

    private static IEnumerable<string> PasswordsIn(string connectionString) =>
        connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .Where(parts => parts.Length == 2 && parts[1].Length > 0
                && parts[0].Trim() is var key
                && (key.Equals("password", StringComparison.OrdinalIgnoreCase) || key.Equals("pwd", StringComparison.OrdinalIgnoreCase)))
            .Select(parts => parts[1]);

    [GeneratedRegex(@"\b(password|pwd)\s*=\s*[^;\s]+", RegexOptions.IgnoreCase)]
    private static partial Regex PasswordPair();

    [GeneratedRegex(@"[\p{Cc}]+")]
    private static partial Regex ControlCharacters();
}
