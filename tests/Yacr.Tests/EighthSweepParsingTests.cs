using Xunit;
using Yacr.Core.Chat;
using Yacr.Core.Settings;
using Yacr.Core.YouTube;

namespace Yacr.Tests;

/// <summary>Regressions from the eighth bug sweep (parsing).</summary>
public class EighthSweepParsingTests
{
    // An escaped lone surrogate ("\ud83d" with no low half) is valid JSON,
    // but JsonElement.GetString throws InvalidOperationException on it.
    // The YouTube client only turns JsonException into a retry, so one such
    // message ended the whole YouTube connection with an error, and kept
    // doing so on every reconnect while it was in the chat window.
    private static string ChatReply(string text, string author = "bob") =>
        "{\"continuationContents\":{\"liveChatContinuation\":{" +
        "\"continuations\":[{\"timedContinuationData\":{\"continuation\":\"next\",\"timeoutMs\":5}}]," +
        "\"actions\":[{\"addChatItemAction\":{\"item\":{\"liveChatTextMessageRenderer\":{" +
        "\"id\":\"m1\",\"authorName\":{\"simpleText\":\"" + author + "\"}," +
        "\"message\":{\"runs\":[{\"text\":\"" + text + "\"}]}}}}}]}}}";

    [Fact]
    public void A_youtube_message_with_a_lone_surrogate_is_read_not_fatal()
    {
        var batch = YouTubeChatParser.Parse(ChatReply(@"hi \ud83d there \ude00!", author: @"al\udc00"));

        var message = Assert.Single(batch.Messages);
        Assert.Equal("hi � there �!", message.Text);
        Assert.Equal("al�", message.Author);
        Assert.Equal("next", batch.Continuation);
    }

    [Fact]
    public void Youtube_escapes_that_are_valid_are_unchanged()
    {
        var batch = YouTubeChatParser.Parse(ChatReply(@"😀 \\ud83d é\n\""q\"" \ud83d"));

        Assert.Equal("\U0001F600 \\ud83d é\n\"q\" �", Assert.Single(batch.Messages).Text);
    }

    [Fact]
    public void A_youtube_page_with_a_lone_surrogate_in_its_chat_token_does_not_throw()
    {
        string html = "<html>\"liveChatRenderer\":{\"continuations\":[{\"reloadContinuationData\":" +
                      "{\"continuation\":\"ab\\ud83dcd\"}}]} ytInitialData</html>";

        var page = YouTubePage.Parse(html);

        Assert.Equal("ab�cd", page.Continuation);
    }

    // The same exception escaped the settings readers, so a hand-edited or
    // imported settings file with such a string crashed the app at startup
    // instead of loading (saving already writes U+FFFD in its place).
    [Fact]
    public void Settings_strings_with_a_lone_surrogate_load_like_a_saved_file()
    {
        var path = Path.Combine(TestDirs.NewTempDir(), "settings.json");
        File.WriteAllText(path, """
            {
              "chat_blocked_words": ["a\ud83db", "😀"],
              "chat_replacements": [["x\udc00", "y"]],
              "chat_inline_presets": {"hype": "voice:bob\ud83d"},
              "chat_mutes": {"bob": "\ud83d"},
              "chat_custom_voices": {"zed": {"voice_name": "sapi:Zira\ud83d", "speed": "\ud83d", "volume": 70}}
            }
            """);
        var s = new SettingsStore(path);

        Assert.Equal(new[] { "a�b", "\U0001F600" }, s.LoadStringList("chat_blocked_words"));
        Assert.Equal(("x�", "y"), Assert.Single(s.LoadPairs("chat_replacements")));
        Assert.Equal("voice:bob�", s.LoadStringMap("chat_inline_presets")["hype"]);
        Assert.Empty(s.LoadMutes(0));
        Assert.Equal(new CustomVoice("sapi:Zira�", 100, 70), s.LoadCustomVoices()["zed"]);
    }

    // Plain settings (GetStr / GetInt on a string) had the same throw.
    [Fact]
    public void Plain_settings_with_a_lone_surrogate_read_without_throwing()
    {
        var path = Path.Combine(TestDirs.NewTempDir(), "settings.json");
        File.WriteAllText(path, """{"voice_name": "Zira\ud83d", "volume": "\ud83d"}""");
        var s = new SettingsStore(path);

        Assert.Equal("Zira�", s.GetStr("voice_name"));
        Assert.Equal(42, s.GetInt("volume", 42));
    }
}
