using Xunit;
using Yacr.Core.Chat;
using Yacr.Core.Settings;

namespace Yacr.Tests;

public class ChatConnectionsTests
{
    private static SettingsStore NewSettings() =>
        new(Path.Combine(TestDirs.NewTempDir(), "settings.json"));

    [Fact]
    public void A_fresh_install_shows_only_twitch() =>
        Assert.Equal(new[] { ChatConnections.Twitch }, ChatConnections.Load(NewSettings()));

    [Theory]
    [InlineData("shroud", "", new[] { "twitch" })]
    [InlineData("", "@LofiGirl", new[] { "youtube" })]
    [InlineData("shroud", "@LofiGirl", new[] { "twitch", "youtube" })]
    public void Before_a_choice_the_used_channels_decide(string twitch, string youTube, string[] expected)
    {
        var settings = NewSettings();
        settings.SetStr("twitch_channel", twitch);
        settings.SetStr("youtube_channel", youTube);

        Assert.Equal(expected, ChatConnections.Load(settings));
    }

    [Fact]
    public void A_saved_choice_wins_and_keeps_display_order()
    {
        var settings = NewSettings();
        settings.SetStr("twitch_channel", "shroud");

        ChatConnections.Save(settings, new[] { "youtube", "bogus", "twitch" });
        Assert.Equal(new[] { "twitch", "youtube" }, ChatConnections.Load(settings));

        ChatConnections.Save(settings, Array.Empty<string>());
        Assert.Empty(ChatConnections.Load(settings));
    }
}
