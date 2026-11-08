using System.Diagnostics;
using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Email;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>Allowlist domain ở cửa gửi (docs/subscription-sync-design.md §7, phương án c).</summary>
public class RecipientAllowlistTests
{
    private static readonly SmtpOptions Smtp = new();

    private static OutgoingEmail Mail(string to) => new(Guid.NewGuid(), to, "A", "s", "t", "<p>h</p>", "tag");

    private static IEnumerable<string> Errors(string? allowed, string host) => RecipientDomainPolicy.Validate(allowed, host);

    private static NotificationOptions Options(string allowed)
    {
        var o = new NotificationOptions();
        o.Recipients.AllowedDomains = allowed;
        return o;
    }

    [Theory]
    [InlineData("test.invalid", "a@test.invalid", true)]
    [InlineData("test.invalid", "a@TEST.invalid", true)]
    [InlineData("TEST.INVALID", "a@test.invalid", true)]
    [InlineData("a.test, b.test", "x@b.test", true)]
    [InlineData("test.invalid", "a@other.invalid", false)]
    [InlineData("test.invalid", "a@sub.test.invalid", false)]
    [InlineData("test.invalid", "a@nottest.invalid", false)]
    [InlineData("", "a@test.invalid", false)]
    [InlineData(null, "a@test.invalid", false)]
    [InlineData("  ,  ", "a@test.invalid", false)]
    [InlineData("*", "anyone@anywhere.example", true)]
    public void Domain_matching(string? allowed, string email, bool expected)
    {
        Assert.Equal(expected, RecipientDomainPolicy.Parse(allowed).IsAllowed(email));
    }

    [Fact]
    public void Address_is_refused_when_an_allowed_domain_appears_only_before_a_foreign_one()
    {
        Assert.False(RecipientDomainPolicy.Parse("test.invalid").IsAllowed("a@test.invalid@evil.example"));
    }

    [Theory]
    [InlineData("mailhog")]
    [InlineData("localhost")]
    [InlineData("MailHog")]
    public void Wildcard_is_accepted_on_a_sandbox_smtp(string host) => Assert.Empty(Errors("*", host));

    [Theory]
    [InlineData("smtp.example.org")]
    [InlineData("mailhog.example.org")]
    [InlineData("127.0.0.1")]
    [InlineData("")]
    public void Wildcard_is_refused_on_any_other_smtp(string host)
    {
        Assert.Contains("Smtp:Host", Assert.Single(Errors("*", host)));
    }

    [Fact]
    public void Wildcard_must_stand_alone() => Assert.Single(Errors("*, test.invalid", "mailhog"));

    [Theory]
    [InlineData("a@test.invalid")]
    [InlineData("-bad.test")]
    [InlineData("bad..test")]
    [InlineData("has space.test")]
    public void Malformed_domain_is_refused(string entry) => Assert.Single(Errors(entry, "mailhog"));

    [Fact]
    public void Listed_domains_are_fine_on_a_real_smtp() => Assert.Empty(Errors("example.org, test.invalid", "smtp.example.org"));

    [Fact]
    public void Empty_list_is_valid_and_means_nobody() => Assert.Empty(Errors(string.Empty, "smtp.example.org"));

    [Fact]
    public void Validator_reads_the_smtp_host()
    {
        var real = new RecipientOptionsValidator(Microsoft.Extensions.Options.Options.Create(new SmtpOptions { Host = "smtp.example.org" }));
        var sandbox = new RecipientOptionsValidator(Microsoft.Extensions.Options.Options.Create(new SmtpOptions { Host = "mailhog" }));

        Assert.True(real.Validate(null, Options("*")).Failed);
        Assert.True(sandbox.Validate(null, Options("*")).Succeeded);
    }

    [Fact]
    public void Shipped_appsettings_sends_to_nobody()
    {
        var config = new ConfigurationBuilder().AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json")).Build();
        var options = new NotificationOptions();
        config.GetSection(NotificationOptions.SectionName).Bind(options);

        Assert.Equal(string.Empty, options.Recipients.AllowedDomains);
        Assert.False(RecipientDomainPolicy.Parse(options.Recipients.AllowedDomains).IsAllowed("a@test.invalid"));
    }

    [Fact]
    public void Factory_refuses_a_domain_outside_the_list_as_permanent()
    {
        var ex = Assert.Throws<PermanentEmailException>(() =>
            MimeMessageFactory.Create(Mail("a@other.invalid"), Smtp, RecipientDomainPolicy.Parse("test.invalid")));

        Assert.DoesNotContain("a@other.invalid", ex.Message);
    }

    [Fact]
    public void Factory_accepts_a_listed_domain()
    {
        var message = MimeMessageFactory.Create(Mail("a@test.invalid"), Smtp, RecipientDomainPolicy.Parse("test.invalid"));

        Assert.Equal("a@test.invalid", Assert.Single(message.To.Mailboxes).Address);
    }

    [Fact]
    public async Task Real_sender_refuses_before_touching_the_network()
    {
        // Cổng 1 không có gì lắng nghe: lỗi vĩnh viễn (không phải lỗi kết nối tạm thời) chứng tỏ bị chặn trước khi kết nối.
        var sender = new SmtpEmailSender(
            Microsoft.Extensions.Options.Options.Create(new SmtpOptions { Host = "127.0.0.1", Port = 1 }),
            Microsoft.Extensions.Options.Options.Create(Options("test.invalid")));

        await Assert.ThrowsAsync<PermanentEmailException>(() => sender.SendAsync(Mail("a@other.invalid"), default));
    }

    /// <summary>Đặt chốt thật vào đường gửi của host test: sender giả nhưng đi qua đúng <see cref="MimeMessageFactory"/>.</summary>
    private static void ApplyPolicy(NotificationTestHost host, string allowed)
    {
        var policy = RecipientDomainPolicy.Parse(allowed);
        host.Sender.FailWith = mail =>
        {
            try
            {
                MimeMessageFactory.Create(mail, Smtp, policy);
                return null;
            }
            catch (PermanentEmailException ex)
            {
                return ex;
            }
        };
    }

    [Fact]
    public async Task Consumer_path_records_rejected_and_keeps_the_in_app_notification()
    {
        var host = new NotificationTestHost([TestData.Alice]);
        ApplyPolicy(host, "test.invalid");

        var outcome = await host.HandleAsync(TestData.Notice(TestData.AqiEvent()));

        Assert.Empty(host.Sender.Sent);
        var delivery = Assert.Single(host.Memory.Deliveries);
        Assert.Equal(DeliveryStatus.Rejected, delivery.Status);
        Assert.Contains("recipient domain not allowed", delivery.Detail);
        Assert.Single(host.Memory.Notifications);
        Assert.NotNull(outcome);
    }

    [Fact]
    public async Task Sweeper_path_is_blocked_too_for_mail_scheduled_before_the_list_was_tightened()
    {
        var host = new NotificationTestHost([TestData.Alice]);
        host.Sender.FailTransiently(TestData.Alice.Email, times: 1);
        await host.HandleAsync(TestData.Notice(TestData.AqiEvent()));
        Assert.Equal(DeliveryStatus.Failed, Assert.Single(host.Memory.Deliveries).Status);

        ApplyPolicy(host, "test.invalid");
        host.Time.Advance(TimeSpan.FromMinutes(10));
        await host.Sweeper.RunOnceAsync(default);

        Assert.Empty(host.Sender.Sent);
        Assert.Equal(DeliveryStatus.Rejected, Assert.Single(host.Memory.Deliveries).Status);
    }

    [Fact]
    public async Task Real_process_refuses_to_start_with_wildcard_on_a_real_smtp()
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "EnviroWatch.Notification.Worker.dll"));
        start.Environment["DOTNET_ENVIRONMENT"] = "Production";
        start.Environment["Smtp__Host"] = "smtp.example.org";
        start.Environment["Notification__Recipients__AllowedDomains"] = "*";

        // Trỏ vào nơi không tồn tại: nếu validator hỏng và tiến trình đi tiếp, nó không được chạm notification_db / vhost "/" của máy dev.
        start.Environment["ConnectionStrings__Default"] = "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=1";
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
            throw new TimeoutException("Worker did not exit within 60 s.");
        }

        var output = await stdout + await stderr;
        Assert.Equal(1, process.ExitCode);
        Assert.Contains("Notification:Recipients:AllowedDomains", output);
        Assert.DoesNotContain("   at ", output); // một dòng lý do, không phải stack trace
    }
}
