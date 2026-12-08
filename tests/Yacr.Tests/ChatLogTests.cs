using Xunit;
using Yacr.Core.Chat;

namespace Yacr.Tests;

public class ChatLogTests
{
    private static readonly DateTime Time = new(2026, 1, 2, 9, 5, 7);

    [Fact]
    public void Lines_are_formatted_like_the_python_log()
    {
        Assert.Equal("[09:05:07] alice: hi there", ChatLog.FormatLine(Time, "alice", "hi there", false));
        Assert.Equal("[09:05:07] * alice dances", ChatLog.FormatLine(Time, "alice", "dances", true));
    }

    [Theory]
    [InlineData("[09:05:07] alice: hi there", "alice")]
    [InlineData("[09:05:07] * bob dances", "bob")]
    [InlineData("[09:05:07] carol_99: x", "carol_99")]
    [InlineData("--- joining #chan ---", null)]
    [InlineData("alice: no timestamp", null)]
    [InlineData("", null)]
    public void Nick_is_parsed_from_a_log_line(string line, string? nick)
    {
        Assert.Equal(nick, ChatLog.ParseNickFromLine(line));
    }

    [Fact]
    public void Mute_durations_match_the_python_menu()
    {
        Assert.Equal(new (string, int?)[]
        {
            ("1 minute", 60), ("5 minutes", 300), ("15 minutes", 900),
            ("1 hour", 3600), ("6 hours", 21600), ("Indefinitely", null),
        }, ChatLog.MuteDurations);
    }
}
