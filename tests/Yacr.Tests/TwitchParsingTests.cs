using Xunit;
using Yacr.Core.Twitch;

namespace Yacr.Tests;

public class TwitchParsingTests
{
    [Fact]
    public void Privmsg_with_tags_yields_nick_text_and_emotes()
    {
        var e = IrcLineParser.Parse(
            "@badge-info=;color=#FF0000;emotes=25:0-4,12-16/1902:6-10;id=abc :alice!alice@alice.tmi.twitch.tv PRIVMSG #chan :Kappa Keepo Kappa");

        var msg = Assert.IsType<IrcChatMessage>(e);
        Assert.Equal("alice", msg.Nick);
        Assert.Equal("Kappa Keepo Kappa", msg.Text);
        Assert.False(msg.IsAction);
        Assert.Equal("25:0-4,12-16/1902:6-10", msg.EmotesTag);
        Assert.Equal("abc", msg.Id);
    }

    [Fact]
    public void Moderator_deletions_are_parsed()
    {
        Assert.Equal(new Yacr.Core.Chat.ChatModeration(Yacr.Core.Chat.ChatModerationKind.DeleteMessage, "abc-123"),
            IrcLineParser.Parse("@login=ronni;room-id=;target-msg-id=abc-123;tmi-sent-ts=1 :tmi.twitch.tv CLEARMSG #dallas :HeyGuys"));
        Assert.Equal(new Yacr.Core.Chat.ChatModeration(Yacr.Core.Chat.ChatModerationKind.ClearUser, "ronni"),
            IrcLineParser.Parse("@ban-duration=350;room-id=1;target-user-id=2;tmi-sent-ts=1 :tmi.twitch.tv CLEARCHAT #dallas :ronni"));
        Assert.Equal(new Yacr.Core.Chat.ChatModeration(Yacr.Core.Chat.ChatModerationKind.ClearAll),
            IrcLineParser.Parse("@room-id=1;tmi-sent-ts=1 :tmi.twitch.tv CLEARCHAT #dallas"));
    }

    [Fact]
    public void Chat_text_naming_a_moderation_command_is_still_a_message()
    {
        var msg = Assert.IsType<IrcChatMessage>(
            IrcLineParser.Parse("@id=m1 :bob!bob@bob.tmi.twitch.tv PRIVMSG #chan :lol CLEARCHAT #chan"));
        Assert.Equal("lol CLEARCHAT #chan", msg.Text);
        Assert.IsType<IrcChatMessage>(
            IrcLineParser.Parse(":bob!bob@bob.tmi.twitch.tv PRIVMSG #chan :a CLEARMSG b"));
    }

    [Fact]
    public void Privmsg_without_tags_has_empty_emotes()
    {
        var msg = Assert.IsType<IrcChatMessage>(
            IrcLineParser.Parse(":bob!bob@bob.tmi.twitch.tv PRIVMSG #chan :hello : world"));

        Assert.Equal("bob", msg.Nick);
        Assert.Equal("hello : world", msg.Text);
        Assert.Equal("", msg.EmotesTag);
    }

    [Fact]
    public void Ctcp_action_is_unwrapped()
    {
        var msg = Assert.IsType<IrcChatMessage>(
            IrcLineParser.Parse(":carol!c@c PRIVMSG #chan :\u0001ACTION dances around\u0001"));

        Assert.True(msg.IsAction);
        Assert.Equal("dances around", msg.Text);
    }

    [Fact]
    public void Ping_returns_its_payload()
    {
        var ping = Assert.IsType<IrcPing>(IrcLineParser.Parse("PING :tmi.twitch.tv"));

        Assert.Equal(":tmi.twitch.tv", ping.Payload);
    }

    [Theory]
    [InlineData("")]
    [InlineData(":tmi.twitch.tv 001 justinfan123 :Welcome, GLHF!")]
    [InlineData(":x!x@x PRIVMSG #chan")]                 // no message part
    [InlineData("@tags-only")]
    public void Other_lines_are_ignored(string line)
    {
        Assert.Null(IrcLineParser.Parse(line));
    }

    [Fact]
    public void Channel_name_is_normalized()
    {
        Assert.Equal("shroud", new TwitchIrcClient("#Shroud").Channel);
    }

    [Fact]
    public void Ffz_emotes_come_from_every_set()
    {
        var codes = EmoteFetcher.ParseFfz("""
        { "sets": { "3": { "emoticons": [ {"name": "LULW"}, {"name": ""}, {"id": 1} ] },
                    "4": { "emoticons": [ {"name": "ZreknarF"} ] },
                    "5": { } } }
        """);

        Assert.Equal(new[] { "LULW", "ZreknarF" }, codes.OrderBy(x => x));
    }

    [Fact]
    public void Bttv_and_7tv_emotes_are_parsed()
    {
        var bttv = EmoteFetcher.ParseBttv("""[ {"code": "catJAM"}, "junk", {"id": "x"} ]""");
        var seven = EmoteFetcher.Parse7Tv("""{ "emotes": [ {"name": "EZ"}, 5, {"id": 1} ] }""");

        Assert.Equal(new[] { "catJAM" }, bttv);
        Assert.Equal(new[] { "EZ" }, seven);
        Assert.Empty(EmoteFetcher.ParseFfz("{}"));
        Assert.Empty(EmoteFetcher.Parse7Tv("{}"));
    }
}
