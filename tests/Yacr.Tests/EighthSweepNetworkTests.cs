using Xunit;
using Yacr.Core.Chat;
using Yacr.Core.Settings;
using Yacr.Core.Twitch;

namespace Yacr.Tests;

/// <summary>Regression tests for the eighth bug sweep (network / external API boundaries).</summary>
public class EighthSweepNetworkTests
{
    private sealed class CapturingConnection : IChatConnection
    {
        public CapturingConnection(string channel) => Channel = channel;

        public string Channel { get; }
        public bool IsRunning { get; private set; }
        public event Action<IrcChatMessage>? Message { add { } remove { } }
        public event Action<string>? Status { add { } remove { } }
        public event Action<ChatModeration>? Moderation { add { } remove { } }
        public event Action? Connected { add { } remove { } }
        public event Action? Disconnected;

        public void Start() => IsRunning = true;

        public void Stop()
        {
            if (!IsRunning) return;
            IsRunning = false;
            Disconnected?.Invoke();
        }

        public bool Wait(int milliseconds) => true;
    }

    // ---- Twitch: a space after the "#" must not end up in the JOIN ---------

    [Theory]
    [InlineData("# Shroud", "shroud")]
    [InlineData("  #  shroud  ", "shroud")]
    [InlineData("#shroud", "shroud")]
    public void Twitch_channel_is_trimmed_after_the_hash_is_removed(string typed, string expected)
    {
        var settings = new SettingsStore(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
        var made = new List<CapturingConnection>();
        using var twitch = new TwitchChatController(settings, channel =>
            {
                var c = new CapturingConnection(channel);
                made.Add(c);
                return c;
            }, _ => TimeSpan.FromMilliseconds(10),
            () => Task.FromResult(new EmoteFetchResult(new HashSet<string>(), new HashSet<string>(),
                new HashSet<string>(), "")));

        Assert.True(twitch.Connect(typed));
        Assert.Equal(expected, Assert.Single(made).Channel);
        Assert.Equal(expected, twitch.SavedChannel);
    }

    [Fact]
    public void Twitch_channel_made_only_of_a_hash_and_spaces_is_refused()
    {
        var settings = new SettingsStore(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
        int made = 0;
        using var twitch = new TwitchChatController(settings, channel =>
            {
                made++;
                return new CapturingConnection(channel);
            }, _ => TimeSpan.FromMilliseconds(10),
            () => Task.FromResult(new EmoteFetchResult(new HashSet<string>(), new HashSet<string>(),
                new HashSet<string>(), "")));

        Assert.False(twitch.Connect("#   "));
        Assert.Equal(0, made);
    }

    [Theory]
    [InlineData("# Shroud", "shroud")]
    [InlineData(" #SHROUD ", "shroud")]
    public void Twitch_irc_client_joins_the_trimmed_channel(string typed, string expected)
    {
        // The constructor makes no connection; Start() is never called.
        var client = new TwitchIrcClient(typed);
        Assert.Equal(expected, client.Channel);
    }
}
