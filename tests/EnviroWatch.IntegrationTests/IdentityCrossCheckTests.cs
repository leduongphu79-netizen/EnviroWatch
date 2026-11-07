using EnviroWatch.Alert.Worker.Domain;
using EnviroWatch.Identity.Api.Domain.Accounts;
using AlertRules = EnviroWatch.Alert.Worker.Domain.AlertRuleCatalog;
using AlertRuleIds = EnviroWatch.Alert.Worker.Domain.AlertRuleIds;
using IdentityMask = EnviroWatch.Identity.Api.Domain.Security.EmailMask;
using IdentityRules = EnviroWatch.Identity.Api.Domain.Rules.AlertRuleCatalog;
using NotificationMask = EnviroWatch.Notification.Worker.Domain.EmailMask;
using NotificationValidator = EnviroWatch.Notification.Worker.NotificationOptionsValidator;

namespace EnviroWatch.IntegrationTests;

/// <summary>
/// Identity giữ BẢN SAO THỨ BA của bảng luật (Contracts không có), viết lại quy tắc email và cách che email (không tham chiếu
/// Notification). Test này ĐỎ khi một bên đổi mà bên kia không (docs/identity-api-design.md §8.2, §3.2, §11).
/// </summary>
public class IdentityCrossCheckTests
{
    [Fact]
    public void Identity_rule_table_matches_alert_field_by_field()
    {
        Assert.Equal(AlertRules.Default.Select(r => r.Id), IdentityRules.All.Select(r => r.Id));

        foreach (var alert in AlertRules.Default)
        {
            var copy = IdentityRules.Find(alert.Id);
            Assert.True(copy is not null, $"Luật '{alert.Code}' có ở Alert nhưng thiếu ở Identity");
            Assert.Equal(alert.Code, copy.Code);
            Assert.Equal(alert.Name, copy.Name);
            Assert.Equal(alert.Severity, copy.Severity);
            Assert.Equal(alert.IsComposite, copy.IsComposite);
            Assert.Equal(AlertRuleIds.For(alert.Code), copy.Id);

            Assert.Equal(alert.Conditions.Count, copy.Conditions.Count);
            for (var i = 0; i < alert.Conditions.Count; i++)
            {
                Assert.Equal(alert.Conditions[i].Metric, copy.Conditions[i].Metric);
                Assert.Equal(alert.Conditions[i].Op.ToSymbol(), copy.Conditions[i].Comparator);
                Assert.Equal(alert.Conditions[i].Threshold, copy.Conditions[i].Threshold);
            }
        }
    }

    public static TheoryData<string> EmailCorpus => new()
    {
        "alice@envirowatch.local", "Bob.Smith+tag@Example.COM", "o'brien@x.test", "a_b-c@sub.domain.org", "x@y.co",
        "user%name@x.test", "first.last@x-y.test", "a@b.c", "plainaddress", "a@@x.test", "a b@x.test", "\"q\"@x.test",
        "a(c)@x.test", "a@[1.2.3.4]", "a@localhost", "ngườidùng@x.test", "a@ví-dụ.vn", "a\r\n@x.test", "<a@x.test>",
        ".a@x.test", "a..b@x.test", "a@x..test", "a@-x.test", "trailing.@x.test", "a,b@x.test", "a;b@x.test",
        new string('l', 64) + "@x.test", new string('l', 65) + "@x.test",
    };

    [Theory]
    [MemberData(nameof(EmailCorpus))]
    public void Every_email_identity_accepts_is_deliverable_by_notification(string input)
    {
        if (EmailAddressRules.TryNormalize(input, out var normalized))
        {
            Assert.True(NotificationValidator.IsValidEmail(normalized), $"Identity nhận '{normalized}' nhưng Notification sẽ từ chối gửi");
        }
    }

    [Theory]
    [MemberData(nameof(EmailCorpus))]
    public void Email_masking_is_identical_in_identity_and_notification(string input)
    {
        Assert.Equal(NotificationMask.Mask(input), IdentityMask.Mask(input));
    }
}
