using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;

namespace EnviroWatch.Notification.Worker.Tests.Infrastructure;

/// <summary>
/// Chạy <c>EnviroWatch.Notification.Worker.dll</c> như một tiến trình THẬT. Biến môi trường khóa ký của máy chạy test bị xóa trước. Mặc định trỏ vào đích
/// KHÔNG TỒN TẠI (bài học N17: tiến trình lỡ khởi động được cũng không chạm <c>notification_db</c> hay vhost <c>/</c>); ca cần DB / broker thật truyền database
/// <c>notification_test_&lt;guid&gt;</c> và vhost <c>envirowatch-test-&lt;guid&gt;</c> của riêng nó.
/// </summary>
public sealed class NotificationProcess : IAsyncDisposable
{
    public const string UnreachableDatabase = "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=1";
    public const string UnreachableBroker = "rabbit.invalid";

    private readonly Process _process;
    private readonly ConcurrentQueue<string> _lines = new();

    private NotificationProcess(Process process)
    {
        _process = process;
        process.OutputDataReceived += (_, e) => Capture(e.Data);
        process.ErrorDataReceived += (_, e) => Capture(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    public IReadOnlyList<string> Lines => _lines.ToArray();

    public string Output => string.Join('\n', _lines);

    public bool HasExited => _process.HasExited;

    public int ExitCode => _process.ExitCode;

    public static NotificationProcess Start(IDictionary<string, string?> environment)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "EnviroWatch.Notification.Worker.dll"));

        start.Environment.Remove("Jwt__SigningKey");
        start.Environment.Remove("JWT_SIGNING_KEY");
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.Environment["DOTNET_ENVIRONMENT"] = "Production";
        start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
        start.Environment["DOTNET_SYSTEM_CONSOLE_ALLOW_ANSI_COLOR_REDIRECTION"] = "false";
        start.Environment["ConnectionStrings__Default"] = UnreachableDatabase;
        start.Environment["RabbitMq__Host"] = UnreachableBroker;
        start.Environment["Smtp__Host"] = "localhost";
        start.Environment["Smtp__Port"] = "1";

        foreach (var (k, v) in environment)
        {
            start.Environment[k] = v;
        }

        return new NotificationProcess(Process.Start(start)!);
    }

    /// <summary>Chạy tới khi tiến trình tự thoát (ca từ chối khởi động). Quá 60 s thì giết và ném lỗi.</summary>
    public static async Task<(int ExitCode, string Output, IReadOnlyList<string> Lines)> RunToExitAsync(IDictionary<string, string?> environment)
    {
        await using var process = Start(environment);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process._process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException("Worker did not exit within 60 s.");
        }

        return (process.ExitCode, process.Output, process.Lines);
    }

    /// <summary>Chờ dòng log thỏa điều kiện. Tiến trình thoát hoặc quá hạn thì ném lỗi kèm log đã có.</summary>
    public async Task<string> WaitForLineAsync(Func<string, bool> match, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var found = _lines.FirstOrDefault(match);
            if (found is not null)
            {
                return found;
            }

            if (_process.HasExited)
            {
                throw new InvalidOperationException($"Worker exited with {_process.ExitCode}:\n{Output}");
            }

            await Task.Delay(100);
        }

        throw new TimeoutException($"Expected log line did not appear:\n{Output}");
    }

    /// <summary>Địa chỉ Kestrel thật (cổng ngẫu nhiên do hệ điều hành cấp).</summary>
    public async Task<Uri> WaitForListeningAddressAsync()
    {
        const string marker = "Now listening on: ";
        var line = await WaitForLineAsync(l => l.Contains(marker, StringComparison.Ordinal), TimeSpan.FromSeconds(60));
        return new Uri(line[(line.IndexOf(marker, StringComparison.Ordinal) + marker.Length)..].Trim());
    }

    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
            await _process.WaitForExitAsync();
        }

        _process.Dispose();
    }

    private void Capture(string? line)
    {
        if (line is not null)
        {
            _lines.Enqueue(line);
        }
    }
}
