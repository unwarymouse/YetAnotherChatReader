using Xunit;
using Yacr.Core.Chat;
using Yacr.Core.Settings;

namespace Yacr.Tests;

/// <summary>Regressions from the Nov 28 bug sweep.</summary>
public class SweepRegressionTests
{
    private static string NewPath() => Path.Combine(TestDirs.NewTempDir(), "settings.json");

    [Fact]
    public void Settings_file_with_a_repeated_key_falls_back_to_defaults()
    {
        var path = NewPath();
        File.WriteAllText(path, """{"speed": 1, "speed": 2}""");

        var s = new SettingsStore(path);

        Assert.Equal(100, s.GetInt("speed", 100));
        Assert.NotNull(s.LoadWarning);
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => s.ImportJson("""{"a": 1, "a": 2}"""));
    }

    [Fact]
    public void An_endless_mute_loads_as_permanent_and_can_be_saved()
    {
        var path = NewPath();
        File.WriteAllText(path, """{"chat_mutes": {"bob": 1e999}}""");
        var s = new SettingsStore(path);

        var mutes = s.LoadMutes(0);

        Assert.True(mutes.ContainsKey("bob"));
        Assert.Null(mutes["bob"]);
        s.SaveMutes(mutes);
    }

    [Fact]
    public void Blocked_words_with_edge_punctuation_and_symbol_replacements_match()
    {
        var pipe = new ChatFilterPipeline(new SettingsStore(NewPath()));
        pipe.BlockedWords.Add("wtf!");
        pipe.BlockedWords.Add(":)");
        pipe.Replacements.Add(("<3", "heart"));

        string body = pipe.BuildSpeechBody("wtf i <3 this :)", "");

        Assert.DoesNotContain("wtf", body);
        Assert.DoesNotContain(":)", body);
        Assert.Contains("heart", body);
    }

    [Fact]
    public void A_blocked_phrase_is_removed_as_a_whole()
    {
        var pipe = new ChatFilterPipeline(new SettingsStore(NewPath()));
        pipe.BlockedWords.Add("bad   phrase");

        Assert.Equal("a here", pipe.BuildSpeechBody("a Bad phrase here", ""));
        Assert.Equal("bad here", pipe.BuildSpeechBody("bad here", ""));
    }

    [Fact]
    public void An_unclosed_action_is_an_action_without_control_characters()
    {
        var msg = Assert.IsType<Yacr.Core.Twitch.IrcChatMessage>(
            Yacr.Core.Twitch.IrcLineParser.Parse(":bob!b@b PRIVMSG #c :\u0001ACTION waves *echo* hi"));

        Assert.True(msg.IsAction);
        Assert.Equal("waves *echo* hi", msg.Text);
        Assert.Equal("x *echo* y", Yacr.Core.InlineTags.TagSyntax.ApplyWithTagsPreserved("x\u0001 *echo* y", t => t));
    }
}
