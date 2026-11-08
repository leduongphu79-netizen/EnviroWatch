using System.Diagnostics;

namespace EnviroWatch.Identity.Api.Tests.Infrastructure;

/// <summary>
/// Chạy <c>EnviroWatch.Identity.Api.dll</c> (bản trong thư mục output của test) như một tiến trình THẬT. Biến môi trường khóa ký của
/// máy chạy test bị xóa trước, chỉ đặt những gì ca test đưa vào. Quá 60 s thì giết tiến trình (ví dụ lỡ khởi động được web host).
/// </summary>
public static class IdentityProcess
{
    public static async Task<(int ExitCode, string Output)> RunAsync(IEnumerable<string> args, IDictionary<string, string?> environment)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "EnviroWatch.Identity.Api.dll"));
        foreach (var a in args)
        {
            start.ArgumentList.Add(a);
        }

        start.Environment.Remove("Jwt__SigningKey");
        start.Environment.Remove("JWT_SIGNING_KEY");
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";

        // Mặc định an toàn, ca test ghi đè khi cần DB test: tiến trình lỡ khởi động được cũng không chạm dịch vụ đang chạy trên máy dev.
        start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
        start.Environment["ConnectionStrings__Default"] = TestData.UnreachableDatabase;
        start.Environment["RabbitMq__Host"] = TestData.UnreachableBroker;

        foreach (var (k, v) in environment)
        {
            start.Environment[k] = v;
        }

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Identity process did not exit within 60 s.");
        }

        return (process.ExitCode, await stdout + await stderr);
    }
}
