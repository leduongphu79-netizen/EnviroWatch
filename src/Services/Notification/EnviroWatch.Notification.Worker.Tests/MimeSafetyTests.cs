using System.Text;
using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Email;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;
using MimeKit;

namespace EnviroWatch.Notification.Worker.Tests;

/// <summary>
/// Test 6 + điều kiện bổ sung 5: kiểm tra HÀNH VI THẬT của MimeKit (serialize ra byte rồi parse lại),
/// cả khi BỎ QUA các lớp chặn của service — không chỉ dựa vào whitelist / sanitizer.
/// </summary>
public class MimeSafetyTests
{
    private const string Injection = "Hello\r\nBcc: evil@attacker.test\r\nX-Injected: 1";
    private static readonly SmtpOptions Smtp = new();
    private static readonly RecipientDomainPolicy AnyDomain = RecipientDomainPolicy.Parse(RecipientDomainPolicy.Wildcard);

    // ---------------- MimeKit một mình (không có sanitizer của service) ----------------

    [Fact]
    public void MimeKit_alone_does_not_turn_crlf_in_subject_into_a_new_header()
    {
        var message = NewRawMessage();
        message.Subject = Injection;

        var (raw, parsed) = RoundTrip(message);

        AssertNoInjectedHeader(raw, parsed);
    }

    [Fact]
    public void MimeKit_alone_does_not_turn_crlf_in_a_custom_header_value_into_a_new_header()
    {
        var message = NewRawMessage();
        message.Headers.Add(MimeMessageFactory.AlertHeader, Injection);

        var (raw, parsed) = RoundTrip(message);

        AssertNoInjectedHeader(raw, parsed);
    }

    [Fact]
    public void MimeKit_alone_does_not_turn_crlf_in_a_display_name_into_a_new_header()
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress("EnviroWatch", "no-reply@envirowatch.local"));
        message.To.Add(new MailboxAddress(Injection, "alice@envirowatch.local"));
        message.Subject = "s";
        message.Body = new TextPart("plain") { Text = "x" };

        var (raw, parsed) = RoundTrip(message);

        AssertNoInjectedHeader(raw, parsed);
        Assert.Equal("alice@envirowatch.local", Assert.Single(parsed.To.Mailboxes).Address);
    }

    // ---------------- đường đi thật của service ----------------

    [Fact]
    public void Full_pipeline_with_html_and_crlf_in_event_advice_produces_a_clean_mime_message()
    {
        var notice = TestData.Notice(TestData.RespiratoryEvent(
            advice: "<script>alert(1)</script>\r\nBcc: evil@attacker.test\r\n\r\n<b>body injection</b>"));
        var email = EmailRenderer.Render(notice, "Alice\r\nBcc: evil@attacker.test", Guid.NewGuid());
        var deliveryId = Guid.Parse("11111111-2222-4333-8444-555555555555");

        var message = MimeMessageFactory.Create(
            new OutgoingEmail(deliveryId, "alice@envirowatch.local", "Alice\r\nBcc: evil@attacker.test",
                email.Subject, email.TextBody, email.HtmlBody, notice.Tag),
            Smtp,
            AnyDomain);
        var (raw, parsed) = RoundTrip(message);

        AssertNoInjectedHeader(raw, parsed);

        // Chỉ đúng những header top-level mong đợi.
        var names = parsed.Headers.Select(h => h.Field).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Subset(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "From", "To", "Subject", "Message-Id", "Date", "MIME-Version", "Content-Type", MimeMessageFactory.AlertHeader
            },
            names);

        Assert.Equal("[EnviroWatch] WARNING: Respiratory risk (polluted + humid air) in Hanoi", parsed.Subject);
        Assert.Equal($"{deliveryId:N}@envirowatch.local", parsed.MessageId);
        Assert.Equal("respiratory-risk; region=hanoi", parsed.Headers[MimeMessageFactory.AlertHeader]);
        Assert.Equal("alice@envirowatch.local", Assert.Single(parsed.To.Mailboxes).Address);

        // multipart/alternative: text + html; html không còn thẻ thực thi được.
        Assert.IsType<MultipartAlternative>(parsed.Body);
        Assert.DoesNotContain("<script>", parsed.HtmlBody);
        Assert.DoesNotContain("<b>body injection", parsed.HtmlBody);
        Assert.Contains("&lt;script&gt;", parsed.HtmlBody);

        // Advice nằm trên MỘT dòng trong bản text, không tách được phần thân thứ hai.
        var adviceLine = parsed.TextBody.Split('\n').Single(l => l.StartsWith("What to do:", StringComparison.Ordinal));
        Assert.Contains("Bcc: evil@attacker.test", adviceLine);
    }

    [Theory]
    [InlineData("\"a\r\nRCPT TO:<evil@attacker.test>\"@envirowatch.local")] // GHSA-g7hc-96xr-gvvx
    [InlineData("alice@envirowatch.local\r\nBcc: evil@attacker.test")]
    [InlineData("Alice <alice@envirowatch.local>")]
    [InlineData("alice@envirowatch.local, evil@attacker.test")]
    [InlineData("")]
    public void Factory_rejects_unsafe_recipient_addresses_as_permanent(string to)
    {
        var email = new OutgoingEmail(Guid.NewGuid(), to, "x", "s", "t", "<p>h</p>", "tag");

        Assert.Throws<PermanentEmailException>(() => MimeMessageFactory.Create(email, Smtp, AnyDomain));
    }

    // ---------------- helpers ----------------

    private static MimeMessage NewRawMessage()
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress("EnviroWatch", "no-reply@envirowatch.local"));
        message.To.Add(new MailboxAddress("Alice", "alice@envirowatch.local"));
        message.Body = new TextPart("plain") { Text = "body" };
        return message;
    }

    private static (string Raw, MimeMessage Parsed) RoundTrip(MimeMessage message)
    {
        using var output = new MemoryStream();
        // Ghim CRLF: FormatOptions.Default xuống dòng theo hệ điều hành (Linux = LF), còn thư đi qua SMTP luôn là CRLF.
        var options = FormatOptions.Default.Clone();
        options.NewLineFormat = NewLineFormat.Dos;
        message.WriteTo(options, output);
        var bytes = output.ToArray();
        using var input = new MemoryStream(bytes);
        return (Encoding.UTF8.GetString(bytes), MimeMessage.Load(input));
    }

    private static void AssertNoInjectedHeader(string raw, MimeMessage parsed)
    {
        var headerBlock = raw[..raw.IndexOf("\r\n\r\n", StringComparison.Ordinal)];
        var topLevelNames = headerBlock
            .Split("\r\n")
            .Where(line => line.Length > 0 && line[0] is not (' ' or '\t'))
            .Select(line => line[..line.IndexOf(':')])
            .ToList();

        Assert.DoesNotContain("Bcc", topLevelNames, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("X-Injected", topLevelNames, StringComparer.OrdinalIgnoreCase);
        Assert.Empty(parsed.Bcc);
        Assert.Empty(parsed.Cc);
        Assert.DoesNotContain(parsed.Headers, h => h.Field.Equals("X-Injected", StringComparison.OrdinalIgnoreCase));
        Assert.Single(parsed.To.Mailboxes);
    }
}
