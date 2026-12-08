using Xunit;
using Yacr.Core.Chat;
using Yacr.Core.Settings;

namespace Yacr.Tests;

public class IntroStingersControllerTests
{
    private static SettingsStore NewSettings() =>
        new(Path.Combine(TestDirs.NewTempDir(), "settings.json"));

    [Fact]
    public void Off_by_default_and_entries_persist()
    {
        var settings = NewSettings();
        var stingers = new IntroStingersController(settings);
        Assert.False(stingers.Enabled);

        stingers.SetEnabled(true);
        Assert.True(stingers.Add(" Alice ", IntroStingersController.KindTts, "{nick} has arrived"));
        Assert.False(stingers.Add("ALICE", IntroStingersController.KindSoundbite, "fart"));   // duplicate nick
        Assert.False(stingers.Add("bob", "video", "x"));                                      // bad kind
        Assert.False(stingers.Add("bob", IntroStingersController.KindTts, ""));
        Assert.True(stingers.Add("bob", IntroStingersController.KindSoundbite, "fart"));

        var reloaded = new IntroStingersController(settings);
        Assert.True(reloaded.Enabled);
        Assert.Equal(new[]
        {
            new IntroStinger("Alice", "tts", "{nick} has arrived"), new IntroStinger("bob", "soundbite", "fart"),
        }, reloaded.Entries);

        reloaded.RemoveAt(0);
        reloaded.RemoveAt(99);                                 // out of range: ignored
        Assert.Equal("bob", Assert.Single(new IntroStingersController(settings).Entries).Nick);
    }

    [Fact]
    public void Lookup_is_case_insensitive()
    {
        var stingers = new IntroStingersController(NewSettings());
        stingers.Add("Alice", IntroStingersController.KindSoundbite, "fart");

        Assert.Equal("fart", stingers.FindForNick("  ALICE ")!.Content);
        Assert.Null(stingers.FindForNick("bob"));
        Assert.Null(stingers.FindForNick(""));
        Assert.Null(stingers.FindForNick(null));
    }

    [Fact]
    public void Seen_set_is_per_session_and_cleared_when_disabled()
    {
        var stingers = new IntroStingersController(NewSettings());
        stingers.SetEnabled(true);
        Assert.False(stingers.IsSeen("alice"));

        stingers.MarkSeen(" Alice ");
        Assert.True(stingers.IsSeen("ALICE"));

        stingers.SetEnabled(false);
        Assert.False(stingers.IsSeen("alice"));
    }

    [Fact]
    public void Loader_drops_malformed_entries()
    {
        var path = Path.Combine(TestDirs.NewTempDir(), "settings.json");
        File.WriteAllText(path, """
        { "chat_intro_stingers": [ ["alice", "tts", "hi {nick}"], ["bob", "video", "x"], ["", "tts", "x"],
                                   ["carol", "soundbite", ""], ["dave", "soundbite"], "junk",
                                   ["erin", "soundbite", "fart"] ] }
        """);

        var stingers = new IntroStingersController(new SettingsStore(path));

        Assert.Equal(new[] { "alice", "erin" }, stingers.Entries.Select(e => e.Nick));
    }
}
