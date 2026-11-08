using System.Collections.Concurrent;
using Serilog.Core;
using Serilog.Events;

namespace EnviroWatch.Gateway.Tests.Infrastructure;

/// <summary>
/// Sink Serilog đăng ký qua DI (<c>ReadFrom.Services</c> trong <c>UseEnviroWatchSerilog</c>): đi qua ĐÚNG pipeline Serilog thật với mức lọc
/// thật của <c>appsettings.json</c>. Ghi message đã render + mọi property + exception đầy đủ (stack trace).
/// </summary>
public sealed class CapturingSink : ILogEventSink
{
    private readonly ConcurrentQueue<(LogEventLevel Level, string Source, string Text)> _events = new();

    public IReadOnlyList<(LogEventLevel Level, string Source, string Text)> Events => _events.ToArray();

    public string AllText => string.Join('\n', Events.Select(e => e.Text));

    public void Emit(LogEvent logEvent)
    {
        var source = logEvent.Properties.TryGetValue("SourceContext", out var s) ? s.ToString().Trim('"') : string.Empty;
        var properties = string.Join(" ", logEvent.Properties.Select(p => $"{p.Key}={p.Value}"));
        _events.Enqueue((logEvent.Level, source,
            $"{logEvent.RenderMessage()} | {properties}{(logEvent.Exception is null ? string.Empty : "\n" + logEvent.Exception)}"));
    }

    public int Count(string needle) => Events.Sum(e => CountIn(e.Text, needle));

    private static int CountIn(string text, string needle)
    {
        var count = 0;
        for (var i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
