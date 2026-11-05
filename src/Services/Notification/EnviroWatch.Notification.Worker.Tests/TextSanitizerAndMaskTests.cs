using EnviroWatch.Notification.Worker.Domain;

namespace EnviroWatch.Notification.Worker.Tests;

public class TextSanitizerAndMaskTests
{
    [Theory]
    [InlineData("a\r\nb", "a b")]
    [InlineData("a\u2028b\u2029c", "a b c")]
    [InlineData("  lead   and\t\ttrail  ", "lead and trail")]
    [InlineData("zero\u200Bwidth\u202Eoverride", "zero width override")]
    [InlineData("nul\0char", "nul char")]
    [InlineData("<b>kept as text</b>", "<b>kept as text</b>")]
    public void Clean_removes_control_and_format_characters(string input, string expected)
    {
        Assert.Equal(expected, TextSanitizer.Clean(input, 100));
    }

    [Fact]
    public void Clean_truncates_without_splitting_a_surrogate_pair()
    {
        var cleaned = TextSanitizer.Clean("abc😀def", 4);

        Assert.Equal("abc…", cleaned);
    }

    [Theory]
    [InlineData("alice@envirowatch.local", "a***@envirowatch.local")]
    [InlineData("a@x.local", "*@x.local")]
    [InlineData("not-an-email", "***")]
    [InlineData("", "***")]
    public void Mask_keeps_first_letter_and_domain(string input, string expected)
    {
        Assert.Equal(expected, EmailMask.Mask(input));
    }

    [Fact]
    public void Redact_masks_every_address_in_free_text()
    {
        var redacted = EmailMask.Redact("550 5.1.1 <alice@envirowatch.local>: Recipient rejected; cc bob.smith@x.test");

        Assert.Equal("550 5.1.1 <a***@envirowatch.local>: Recipient rejected; cc b***@x.test", redacted);
    }
}
