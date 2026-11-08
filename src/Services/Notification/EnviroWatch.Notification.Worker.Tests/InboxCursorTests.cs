using System.Buffers.Text;
using System.Text;
using EnviroWatch.Notification.Worker.Domain.Inbox;

namespace EnviroWatch.Notification.Worker.Tests;

public class InboxCursorTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 8, 8, 15, 3, 123, 456, TimeSpan.Zero);
    private static readonly Guid Id = Guid.Parse("0b1c2d3e-0000-4000-8000-000000000001");

    private static string Wrap(string plain) => Base64Url.EncodeToString(Encoding.ASCII.GetBytes(plain));

    [Fact]
    public void Round_trip_keeps_microseconds_and_id()
    {
        var text = new InboxCursor(At, Id).Encode();

        Assert.True(InboxCursor.TryParse(text, out var parsed));
        Assert.Equal(At, parsed.CreatedAt);
        Assert.Equal(Id, parsed.Id);
        Assert.Equal(TimeSpan.Zero, parsed.CreatedAt.Offset);
        Assert.True(text.Length <= InboxCursor.MaxLength);
    }

    [Fact]
    public void A_non_utc_offset_encodes_the_same_instant()
    {
        var local = At.ToOffset(TimeSpan.FromHours(7));
        Assert.Equal(new InboxCursor(At, Id).Encode(), new InboxCursor(local, Id).Encode());
    }

    public static TheoryData<string?> Bad()
    {
        var guid = Id.ToString("N");
        return new TheoryData<string?>
        {
            null,
            "",
            " ",
            "not base64 !!",
            new string('a', InboxCursor.MaxLength + 1),
            Wrap("v2.1778000000000000." + guid),
            Wrap("1778000000000000." + guid),
            Wrap("v1.1778000000000000"),
            Wrap("v1.1778000000000000." + guid + ".x"),
            Wrap("v1.-5." + guid),
            Wrap("v1.+5." + guid),
            Wrap("v1.abc." + guid),
            Wrap("v1.99999999999999999999." + guid),
            Wrap("v1.9223372036854775807." + guid),
            Wrap("v1.1778000000000000.nothex"),
            Wrap("v1.1778000000000000." + Id.ToString("D")),
            Wrap("v1.1778000000000000." + guid.ToUpperInvariant().Replace('0', 'A')),
            Wrap("v1.01778000000000000." + guid),
        };
    }

    [Theory]
    [MemberData(nameof(Bad))]
    public void Anything_else_is_rejected(string? text)
    {
        Assert.False(InboxCursor.TryParse(text, out _));
    }

    [Fact]
    public void Base64_padding_is_not_accepted_as_a_second_spelling()
    {
        var text = new InboxCursor(At, Id).Encode();
        Assert.False(InboxCursor.TryParse(text + "=", out _));
    }
}
