using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using EnviroWatch.Common.Hosting;
using Microsoft.Extensions.Logging;

namespace EnviroWatch.Environmental.Api.Tests;

/// <summary>
/// Bootstrap database lỗi: TIẾN TRÌNH THẬT trỏ vào cổng không có Postgres, không chạm <c>environmental_db</c> hay vhost <c>/</c>.
/// Thoát mã 1, đúng một dòng FTL, không stack trace, không lộ chuỗi kết nối hay mật khẩu.
/// </summary>
public class DatabaseBootstrapFailureTests
{
    private static string ConnectionString(int port, string password) =>
        $"Host=127.0.0.1;Port={port};Database=environmental_test_{Guid.NewGuid():N};Username=bootstrap_test;Password={password};Timeout=1;Command Timeout=1";


    private static async Task<(int ExitCode, string Output)> RunProcessAsync(string connectionString)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "EnviroWatch.Environmental.Api.dll"));
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
        start.Environment["ConnectionStrings__Default"] = connectionString;

        // Đích không tồn tại: tiến trình lỡ khởi động được cũng không chạm broker của máy dev (bài học N17).
        start.Environment["RabbitMq__Host"] = "rabbit.invalid";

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
            throw new TimeoutException("Process did not exit within 60 s.");
        }

        return (process.ExitCode, await stdout + await stderr);
    }

    private static int ClosedPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static int Occurrences(string text, string value) => text.Split(value).Length - 1;

    private static async Task AssertCleanFailure(string connectionString, string password)
    {
        var (exitCode, output) = await RunProcessAsync(connectionString);
        var lines = output.Split('\n');

        Assert.Equal(1, exitCode);
        Assert.Single(lines, l => l.Contains(" FTL] ", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("database bootstrap failed", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains(" ERR] ", StringComparison.Ordinal));
        Assert.DoesNotContain("Unhandled exception", output, StringComparison.Ordinal);

        Assert.Equal(0, Occurrences(output, password));
        Assert.Equal(0, Occurrences(output, connectionString));

        // Đối chứng dương: bộ đếm thật sự thấy giá trị khi nó có mặt.
        Assert.Equal(1, Occurrences($"{output}\n{password}", password));
        Assert.Equal(1, Occurrences($"{output}\n{connectionString}", connectionString));
    }

    [Fact]
    public async Task Connection_refused_exits_1_with_one_fatal_line_and_no_secret()
    {
        var password = $"pw-{Guid.NewGuid():N}";

        await AssertCleanFailure(ConnectionString(ClosedPort(), password), password);
    }

    [Fact]
    public async Task Connection_timeout_exits_1_with_one_fatal_line_and_no_secret()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var password = $"pw-{Guid.NewGuid():N}";
        try
        {
            await AssertCleanFailure(ConnectionString(((IPEndPoint)listener.LocalEndpoint).Port, password), password);
        }
        finally
        {
            listener.Stop();
        }
    }

    private sealed class ListLogger : ILogger
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception), exception));
    }

    [Fact]
    public async Task The_reason_hides_the_connection_string_and_every_password_and_carries_no_exception()
    {
        const string connectionString = "Host=db;Password=s3cret-value;Database=d";
        var log = new ListLogger();

        var ok = await DatabaseBootstrap.TryRunAsync(
            _ => throw new InvalidOperationException("wrapper", new TimeoutException($"cannot use {connectionString}; PASSWORD = other-secret; pwd=third\nsecond line")),
            connectionString,
            log);

        Assert.False(ok);
        var entry = Assert.Single(log.Entries);
        Assert.Equal(LogLevel.Critical, entry.Level);
        Assert.Null(entry.Exception);
        Assert.Contains("TimeoutException", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("s3cret-value", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("other-secret", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("third", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(connectionString, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', entry.Message);
    }

    [Fact]
    public async Task A_successful_bootstrap_logs_nothing()
    {
        var log = new ListLogger();

        Assert.True(await DatabaseBootstrap.TryRunAsync(_ => Task.CompletedTask, "Host=db", log));
        Assert.Empty(log.Entries);
    }
}
