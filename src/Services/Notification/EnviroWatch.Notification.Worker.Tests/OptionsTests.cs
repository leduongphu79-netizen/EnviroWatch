using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace EnviroWatch.Notification.Worker.Tests;

public class OptionsTests
{
    private static readonly string AppSettingsPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");

    [Fact]
    public void Shipped_appsettings_is_valid()
    {
        var (notification, smtp) = Load();

        Assert.True(new NotificationOptionsValidator().Validate(null, notification).Succeeded);
        Assert.True(new SmtpOptionsValidator().Validate(null, smtp).Succeeded);
        Assert.Equal(3, notification.Seed.Subscriptions.Count);
    }

    [Fact]
    public void Seed_is_off_in_shipped_appsettings_and_by_default()
    {
        Assert.False(Load().Notification.Seed.Enabled);
        Assert.False(new SeedOptions().Enabled);
    }

    [Fact]
    public void Demo_subscribers_only_use_fake_envirowatch_local_addresses()
    {
        var (notification, smtp) = Load();

        Assert.All(notification.Seed.Subscriptions, s => Assert.EndsWith("@envirowatch.local", s.Email, StringComparison.Ordinal));
        Assert.EndsWith("@envirowatch.local", smtp.From, StringComparison.Ordinal);
    }

    [Fact]
    public void Seed_validator_rejects_unknown_region_bad_email_bad_severity_unknown_rule_and_duplicates()
    {
        var o = new NotificationOptions();
        var user = Guid.NewGuid();
        o.Seed.Subscriptions.Add(new SeedSubscriptionOptions { UserId = user, Email = "a@envirowatch.local", Region = "atlantis" });
        o.Seed.Subscriptions.Add(new SeedSubscriptionOptions { UserId = user, Email = "a@envirowatch.local\r\nBcc: x@y", Region = "hanoi" });
        o.Seed.Subscriptions.Add(new SeedSubscriptionOptions { UserId = user, Email = "\"q\"@envirowatch.local", Region = "hcmc", MinSeverity = "high" });
        o.Seed.Subscriptions.Add(new SeedSubscriptionOptions { UserId = user, Email = "b@envirowatch.local", Region = "hcmc", Rules = new() { "no-such-rule" } });

        var result = new NotificationOptionsValidator().Validate(null, o);

        Assert.False(result.Succeeded);
        var all = string.Join("\n", result.Failures!);
        Assert.Contains("atlantis", all);
        Assert.Contains("Subscriptions:1:Email", all);
        Assert.Contains("Subscriptions:2:Email", all);
        Assert.Contains("MinSeverity", all);
        Assert.Contains("no-such-rule", all);
        Assert.Contains("trùng", all);
    }

    [Fact]
    public void Numeric_limits_are_validated()
    {
        var o = new NotificationOptions { EmailCooldown = TimeSpan.FromSeconds(-1) };
        o.Delivery.MaxAttempts = 0;
        o.Delivery.ClaimLease = TimeSpan.FromSeconds(1);
        o.RetrySweep.Interval = TimeSpan.Zero;

        var result = new NotificationOptionsValidator().Validate(null, o);

        Assert.Equal(4, result.Failures!.Count());
    }

    private static (NotificationOptions Notification, SmtpOptions Smtp) Load()
    {
        Assert.True(File.Exists(AppSettingsPath), "appsettings.json của worker phải được copy vào output test");
        using var _ = JsonDocument.Parse(File.ReadAllText(AppSettingsPath)); // JSON hợp lệ

        var config = new ConfigurationBuilder().AddJsonFile(AppSettingsPath).Build();
        var notification = new NotificationOptions();
        config.GetSection(NotificationOptions.SectionName).Bind(notification);
        var smtp = new SmtpOptions();
        config.GetSection(SmtpOptions.SectionName).Bind(smtp);
        return (notification, smtp);
    }
}
