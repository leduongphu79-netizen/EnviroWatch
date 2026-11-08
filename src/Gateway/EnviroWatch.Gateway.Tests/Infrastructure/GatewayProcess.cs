using System.Diagnostics;

namespace EnviroWatch.Gateway.Tests.Infrastructure;

/// <summary>
/// Chạy <c>EnviroWatch.Gateway.dll</c> (bản trong output của test) như tiến trình THẬT. Biến khóa của máy chạy test bị xóa trước, chỉ đặt
/// những gì ca test đưa vào. Quá 60 s thì giết (ví dụ lỡ khởi động được web host).
/// </summary>
public static class GatewayProcess
{
    public static async Task<(int ExitCode, string Output)> RunAsync(IDictionary<string, string?> environment)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "EnviroWatch.Gateway.dll"));
        foreach (var name in new[] { "Jwt__SigningKey", "JWT_SIGNING_KEY", "INTERNAL_API_KEY", "Gateway__Introspection__InternalKey" })
        {
            start.Environment.Remove(name);
        }

        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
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
            throw new TimeoutException("Gateway process did not exit within 60 s.");
        }

        return (process.ExitCode, await stdout + await stderr);
    }
}
