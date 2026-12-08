using Xunit;
using Yacr.Core.Chat;
using Yacr.Core.Settings;
using Yacr.Core.Twitch;

namespace Yacr.Tests;

public class TwitchReconnectTests
{
    private sealed class FakeConnection : IChatConnection
    {
        public FakeConnection(string channel) => Channel = channel;

        public string Channel { get; }
        public bool IsRunning { get; private set; }
        public event Action<IrcChatMessage>? Message;
        public event Action<string>? Status;
        public event Action<ChatModeration>? Moderation { add { } remove { } }
        public event Action? Connected;
        public event Action? Disconnected;

        public void Start() => IsRunning = true;

        public void Stop() => Drop();

        public bool Wait(int milliseconds) => true;

        /// <summary>The connection ends (lost, or stopped).</summary>
        public void Drop()
        {
            if (!IsRunning) return;
            IsRunning = false;
            Disconnected?.Invoke();
        }

        public void Join() => Connected?.Invoke();

        public void Say(string nick, string text) => Message?.Invoke(new IrcChatMessage(nick, text, false, ""));

        public void Report(string status) => Status?.Invoke(status);
    }

    private sealed class Rig : IDisposable
    {
        public readonly SettingsStore Settings;
        public readonly List<FakeConnection> Connections = new();
        public readonly List<int> Attempts = new();
        public readonly List<string> Status = new();
        public readonly List<string> Events = new();
        public readonly TwitchChatController Twitch;
        public TimeSpan Delay = TimeSpan.FromMilliseconds(20);

        public Rig(SettingsStore? settings = null, bool autoReconnect = true)
        {
            Settings = settings ?? new SettingsStore(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
            Twitch = new TwitchChatController(Settings, channel =>
            {
                var connection = new FakeConnection(channel);
                lock (Connections) Connections.Add(connection);
                return connection;
            }, attempt =>
            {
                lock (Attempts) Attempts.Add(attempt);
                return Delay;
            }, () => Task.FromResult(new EmoteFetchResult(new HashSet<string>(), new HashSet<string>(),
                new HashSet<string>(), "")));
            Twitch.StatusChanged += s => { lock (Status) Status.Add(s); };
            Twitch.ConnectionClosed += () => { lock (Events) Events.Add("closed"); };
            Twitch.Reconnecting += (attempt, _) => { lock (Events) Events.Add($"reconnecting {attempt}"); };
            Twitch.Reconnected += () => { lock (Events) Events.Add("reconnected"); };
            if (autoReconnect) Twitch.SetAutoReconnect(true);
        }

        public FakeConnection Last { get { lock (Connections) return Connections[^1]; } }

        public int Count { get { lock (Connections) return Connections.Count; } }

        public bool WaitForConnections(int n) => TestDirs.WaitFor(() => Count >= n, 3000);

        public string[] EventsNow() { lock (Events) return Events.ToArray(); }

        public void Dispose() => Twitch.Dispose();
    }

    [Fact]
    public void Without_auto_reconnect_a_lost_connection_just_closes()
    {
        using var rig = new Rig(autoReconnect: false);
        Assert.True(rig.Twitch.Connect("#SomeChannel"));
        Assert.Equal("somechannel", rig.Last.Channel);

        rig.Last.Drop();
        Thread.Sleep(80);

        Assert.Equal(new[] { "closed" }, rig.EventsNow());
        Assert.Equal(1, rig.Count);
        Assert.False(rig.Twitch.IsConnected);
    }

    [Fact]
    public void With_auto_reconnect_a_lost_connection_is_replaced()
    {
        using var rig = new Rig();
        rig.Twitch.Connect("chan");
        int ended = 0;
        rig.Twitch.ConnectionEnded += () => Interlocked.Increment(ref ended);

        rig.Last.Drop();

        Assert.True(rig.Twitch.IsConnected);                     // still trying counts as connected
        Assert.Equal(1, ended);                                  // resets the sticky speaker
        Assert.True(rig.WaitForConnections(2));
        Assert.Equal("chan", rig.Last.Channel);
        Assert.True(rig.Last.IsRunning);
        Assert.Equal(new[] { "reconnecting 1" }, rig.EventsNow());
        Assert.Contains(rig.Status, s => s.StartsWith("Connection lost. Reconnecting to #chan in ", StringComparison.Ordinal));

        rig.Last.Join();
        Assert.Equal(new[] { "reconnecting 1", "reconnected" }, rig.EventsNow());
    }

    [Fact]
    public void Messages_still_arrive_from_the_replacement_connection()
    {
        using var rig = new Rig();
        var heard = new List<string>();
        rig.Twitch.MessageReceived += m => heard.Add(m.Text);
        rig.Twitch.Connect("chan");
        rig.Last.Say("a", "before");

        rig.Last.Drop();
        Assert.True(rig.WaitForConnections(2));
        rig.Last.Say("a", "after");

        Assert.Equal(new[] { "before", "after" }, heard);
    }

    [Fact]
    public void Each_failed_try_waits_longer_until_one_succeeds()
    {
        using var rig = new Rig();
        rig.Twitch.Connect("chan");

        rig.Last.Drop();                                       // attempt 1
        Assert.True(rig.WaitForConnections(2));
        rig.Last.Drop();                                       // never joined: attempt 2
        Assert.True(rig.WaitForConnections(3));
        rig.Last.Drop();                                       // attempt 3
        Assert.True(rig.WaitForConnections(4));
        rig.Last.Join();                                       // success: the count starts over
        rig.Last.Drop();
        Assert.True(rig.WaitForConnections(5));

        lock (rig.Attempts) Assert.Equal(new[] { 1, 2, 3, 1 }, rig.Attempts);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 5)]
    [InlineData(3, 10)]
    [InlineData(4, 20)]
    [InlineData(5, 30)]
    [InlineData(50, 30)]
    public void Default_waits_grow_to_thirty_seconds(int attempt, int seconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(seconds), TwitchChatController.DefaultBackoff(attempt));
    }

    [Fact]
    public void Disconnect_ends_it_even_while_waiting_to_retry()
    {
        using var rig = new Rig();
        rig.Delay = TimeSpan.FromSeconds(30);
        rig.Twitch.Connect("chan");
        rig.Last.Drop();
        Assert.True(rig.Twitch.IsConnected);

        rig.Twitch.Disconnect();
        Thread.Sleep(80);

        Assert.False(rig.Twitch.IsConnected);
        Assert.Equal(new[] { "reconnecting 1", "closed" }, rig.EventsNow());
        Assert.Equal(1, rig.Count);
    }

    [Fact]
    public void Disconnect_while_connected_does_not_reconnect()
    {
        using var rig = new Rig();
        rig.Twitch.Connect("chan");

        rig.Twitch.Disconnect();
        Thread.Sleep(80);

        Assert.Equal(new[] { "closed" }, rig.EventsNow());
        Assert.Equal(1, rig.Count);
    }

    [Fact]
    public void Turning_the_switch_off_while_waiting_gives_up()
    {
        using var rig = new Rig();
        rig.Delay = TimeSpan.FromSeconds(30);
        rig.Twitch.Connect("chan");
        rig.Last.Drop();

        rig.Twitch.SetAutoReconnect(false);

        Assert.False(rig.Twitch.IsConnected);
        Assert.Equal(new[] { "reconnecting 1", "closed" }, rig.EventsNow());
    }

    [Fact]
    public void A_second_connect_is_refused_while_connected_or_retrying()
    {
        using var rig = new Rig();
        rig.Delay = TimeSpan.FromSeconds(30);
        Assert.True(rig.Twitch.Connect("chan"));
        Assert.False(rig.Twitch.Connect("other"));

        rig.Last.Drop();
        Assert.False(rig.Twitch.Connect("other"));
        Assert.False(rig.Twitch.Connect("  "));
    }

    [Fact]
    public void The_switch_is_saved_and_off_by_default()
    {
        var settings = new SettingsStore(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
        using (var rig = new Rig(settings, autoReconnect: false))
        {
            Assert.False(rig.Twitch.AutoReconnect);
            rig.Twitch.SetAutoReconnect(true);
        }
        using var again = new Rig(settings, autoReconnect: false);
        Assert.True(again.Twitch.AutoReconnect);
    }

    [Fact]
    public void Startup_rejoins_only_when_the_app_closed_while_connected()
    {
        var settings = new SettingsStore(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
        using (var rig = new Rig(settings))
        {
            Assert.False(rig.Twitch.ShouldConnectOnStartup);          // never connected
            rig.Twitch.Connect("chan");
        }                                                              // app closes while connected
        using (var rig = new Rig(settings))
        {
            Assert.True(rig.Twitch.ShouldConnectOnStartup);
            Assert.Equal("chan", rig.Twitch.SavedChannel);
            rig.Twitch.Connect("chan");
            rig.Twitch.Disconnect();                                   // the user left on purpose
        }
        using (var rig = new Rig(settings))
            Assert.False(rig.Twitch.ShouldConnectOnStartup);
    }

    [Fact]
    public void Startup_does_not_rejoin_with_the_switch_off()
    {
        var settings = new SettingsStore(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
        using (var rig = new Rig(settings, autoReconnect: false))
            rig.Twitch.Connect("chan");
        using var again = new Rig(settings, autoReconnect: false);
        Assert.False(again.Twitch.ShouldConnectOnStartup);
    }

    [Fact]
    public void The_connected_at_exit_marker_is_not_exported()
    {
        using var rig = new Rig();
        rig.Twitch.Connect("chan");

        Assert.True(rig.Settings.GetBool("twitch_was_connected", false));
        Assert.DoesNotContain("twitch_was_connected", rig.Settings.ExportJson());
        Assert.Contains("twitch_auto_reconnect", rig.Settings.ExportJson());
    }
}
