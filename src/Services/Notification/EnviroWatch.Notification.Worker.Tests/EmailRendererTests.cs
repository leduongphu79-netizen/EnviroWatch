using EnviroWatch.Notification.Worker.Domain;
using EnviroWatch.Notification.Worker.Tests.Infrastructure;

namespace EnviroWatch.Notification.Worker.Tests;

public class EmailRendererTests
{
    private static readonly Guid NotificationId = Guid.Parse("7f3c0000-0000-4000-8000-000000000001");

    [Fact]
    public void Single_alert_email_has_region_name_rule_value_threshold_time_and_advice()
    {
        var email = EmailRenderer.Render(TestData.Notice(TestData.AqiEvent()), "Alice", NotificationId);

        Assert.Equal("[EnviroWatch] WARNING: Unhealthy air quality in Hanoi", email.Subject);
        Assert.StartsWith("Hello Alice,", email.TextBody);
        Assert.Contains("Unhealthy air quality has been detected in Hanoi, Vietnam.", email.TextBody);
        Assert.Contains("Severity:  Warning", email.TextBody);
        Assert.Contains("Since:     2026-11-05 08:15 UTC", email.TextBody);
        Assert.Contains("Reading:   AQI 162 (threshold >= 151)", email.TextBody);
        Assert.Contains("What to do: Limit prolonged outdoor activity; sensitive groups should stay indoors.", email.TextBody);
        Assert.Contains($"Reference: {NotificationId}", email.TextBody);
        Assert.Contains("AQI 162 (threshold &gt;= 151)", email.HtmlBody);
    }

    [Fact]
    public void Composite_alert_email_lists_every_condition()
    {
        var email = EmailRenderer.Render(TestData.Notice(TestData.RespiratoryEvent()), "Alice", NotificationId);

        Assert.Equal("[EnviroWatch] WARNING: Respiratory risk (polluted + humid air) in Hanoi", email.Subject);
        Assert.Contains("Conditions (all met at the same time):", email.TextBody);
        Assert.Contains("    - AQI 162 (threshold >= 101)", email.TextBody);
        Assert.Contains("    - Humidity 92 % (threshold >= 85 %)", email.TextBody);
        Assert.Contains($"What to do: {TestData.RespiratoryAdvice}", email.TextBody);
        Assert.Contains("<li>Humidity 92 % (threshold &gt;= 85 %)</li>", email.HtmlBody);
    }

    [Fact]
    public void Critical_subject_is_labelled_critical()
    {
        Assert.StartsWith("[EnviroWatch] CRITICAL: Very unhealthy air quality in Hanoi",
            EmailRenderer.Subject(TestData.Notice(TestData.CriticalAqiEvent())));
    }

    [Fact]
    public void Email_does_not_contain_internal_ids()
    {
        var notice = TestData.Notice(TestData.AqiEvent());
        var email = EmailRenderer.Render(notice, "Alice", NotificationId);

        foreach (var body in new[] { email.TextBody, email.HtmlBody, email.Subject })
        {
            Assert.DoesNotContain(notice.Key.RuleId.ToString(), body);
            Assert.DoesNotContain(notice.Key.RegionId.ToString(), body);
            Assert.DoesNotContain(TestData.Alice.UserId.ToString(), body);
        }
    }

    [Fact]
    public void Html_body_encodes_event_advice_and_recipient_name()
    {
        var notice = TestData.Notice(TestData.RespiratoryEvent(advice: "<script>alert(1)</script> & <img src=x onerror=y>"));

        var email = EmailRenderer.Render(notice, "<b>Mallory</b>", NotificationId);

        Assert.DoesNotContain("<script>", email.HtmlBody);
        Assert.DoesNotContain("<img", email.HtmlBody);
        Assert.DoesNotContain("<b>Mallory", email.HtmlBody);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt; &amp; &lt;img src=x onerror=y&gt;", email.HtmlBody);
        Assert.Contains("Hello &lt;b&gt;Mallory&lt;/b&gt;,", email.HtmlBody);
    }

    [Fact]
    public void In_app_body_has_no_greeting_or_footer()
    {
        var body = EmailRenderer.InAppBody(TestData.Notice(TestData.AqiEvent()));

        Assert.StartsWith("Unhealthy air quality has been detected in Hanoi", body);
        Assert.DoesNotContain("Hello", body);
        Assert.DoesNotContain("Reference", body);
    }
}
