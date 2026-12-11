using Xunit;
using Yacr.Core.Chat;
using Yacr.Core.Settings;
using Yacr.Core.Twitch;
using Yacr.Core.YouTube;
using static Yacr.Tests.YouTubeFixtures;

namespace Yacr.Tests;

/// <summary>Regression tests for the ninth bug sweep (network / chat sources).</summary>
public class NinthSweepNetworkTests
{
    // ---- Emote sets: one escaped lone surrogate must not lose the whole set ----
    //
    // "\ud83d" with no partner is valid JSON, but JsonElement.GetString()
    // throws InvalidOperationException on it; FetchAsync caught that and
    // reported the service as failed with an empty set.

    [Fact]
    public void Bttv_emote_with_a_lone_surrogate_does_not_lose_the_other_emotes()
    {
        var codes = EmoteFetcher.ParseBttv("[{\"code\":\"bad\\ud83d\"},{\"code\":\"catJAM\"}]");

        Assert.Contains("catJAM", codes);
        Assert.Contains("bad\uFFFD", codes);
    }

    [Fact]
    public void Ffz_emote_with_a_lone_surrogate_does_not_lose_the_other_emotes()
    {
        var codes = EmoteFetcher.ParseFfz(
            "{\"sets\":{\"3\":{\"emoticons\":[{\"name\":\"\\udc00x\"},{\"name\":\"LilZ\"}]}}}");

        Assert.Contains("LilZ", codes);
        Assert.Contains("\uFFFDx", codes);
    }

    [Fact]
    public void SevenTv_emote_with_a_lone_surrogate_does_not_lose_the_other_emotes()
    {
        var codes = EmoteFetcher.Parse7Tv("{\"emotes\":[{\"name\":\"\\ud83d\"},{\"name\":\"EZ\"}]}");

        Assert.Contains("EZ", codes);
        Assert.Contains("\uFFFD", codes);
    }

    [Fact]
    public async Task Fetch_keeps_a_service_whose_list_has_a_lone_surrogate()
    {
        using var http = new HttpClient(new StubHandler(url => url switch
        {
            EmoteFetcher.FfzUrl => "{\"sets\":{\"3\":{\"emoticons\":[{\"name\":\"LilZ\"}]}}}",
            EmoteFetcher.BttvUrl => "[{\"code\":\"x\\ud83d\"},{\"code\":\"catJAM\"}]",
            _ => "{\"emotes\":[{\"name\":\"EZ\"}]}",
        }));

        var result = await EmoteFetcher.FetchAsync(http);

        Assert.Equal("", result.Errors);
        Assert.Contains("catJAM", result.Bttv);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<string, string> _reply;

        public StubHandler(Func<string, string> reply) => _reply = reply;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(_reply(request.RequestUri!.ToString())),
            });
    }

    // ---- YouTube: a short link's host is case-insensitive ----------------------
    //
    // "Youtu.be/..." (a phone capitalises the first letter) was recognised
    // as a link, so it was not read as a handle, but the video pattern only
    // matched lower-case "youtu.be/", so the input was refused outright.

    [Theory]
    [InlineData("Youtu.be/4t4AQ15yj1M")]
    [InlineData("https://YOUTU.BE/4t4AQ15yj1M?si=abc")]
    [InlineData("https://Youtu.Be/4t4AQ15yj1M")]
    public void A_short_link_with_capitals_in_the_host_is_a_video(string input)
    {
        var target = YouTubeTarget.Parse(input);

        Assert.NotNull(target);
        Assert.Equal(YouTubeTargetKind.Video, target.Kind);
        Assert.Equal("4t4AQ15yj1M", target.Id);              // the id itself stays case-sensitive
    }

    // ---- Shared fakes ------------------------------------------------------------

    private static SettingsStore NewSettings() => new(Path.Combine(TestDirs.NewTempDir(), "settings.json"));

    private static Task<EmoteFetchResult> NoEmotes() => Task.FromResult(new EmoteFetchResult(
        new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), ""));

    private sealed class FakeConnection : IChatConnection
    {
        public bool IsRunning { get; private set; }
        public event Action<IrcChatMessage>? Message { add { } remove { } }
        public event Action<string>? Status { add { } remove { } }
        public event Action<ChatModeration>? Moderation { add { } remove { } }
        public event Action? Connected;
        public event Action? Disconnected;

        public void Start() => IsRunning = true;

        public void Stop() => Drop();

        public bool Wait(int milliseconds) => true;

        public void Join() => Connected?.Invoke();

        public void Drop()
        {
            if (!IsRunning) return;
            IsRunning = false;
            Disconnected?.Invoke();
        }
    }

    /// <summary>Every page request gets <c>page</c>; a chat request gets
    /// the reply for its continuation token (the last one repeats).</summary>
    private sealed class ScriptTransport : IYouTubeTransport
    {
        private readonly Func<string> _page;
        private readonly Dictionary<string, Queue<string>> _chats = new();

        public ScriptTransport(Func<string> page) => _page = page;

        public ScriptTransport On(string token, params string[] replies)
        {
            _chats[token] = new Queue<string>(replies);
            return this;
        }

        public Task<string> GetPageAsync(string url, CancellationToken cancel) => Task.FromResult(_page());

        public Task<string> GetChatAsync(string clientVersion, string continuation, CancellationToken cancel)
        {
            lock (_chats)
            {
                var queue = _chats[continuation];
                return Task.FromResult(queue.Count > 1 ? queue.Dequeue() : queue.Peek());
            }
        }

        public void Dispose()
        {
        }
    }

    private static YouTubeChatClient FastClient(string input, IYouTubeTransport transport) =>
        new(input, transport, TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(5));

    // ---- YouTube: a chat that keeps stopping at once must not reset the backoff ----
    //
    // The client raised Connected as soon as it joined, before the chat had
    // shown it works. Connected resets the controller's attempt count, so a
    // stream whose chat stops at once (the client gives up with "keeps
    // ending this chat") was retried every 2 s forever.

    [Fact]
    public void YouTube_chat_that_keeps_stopping_at_once_backs_off_further_each_time()
    {
        var transport = new ScriptTransport(() => Page("PAGE")).On("PAGE", Chat("C1")).On("C1", Chat(null));
        var attempts = new List<int>();
        using var youTube = new YouTubeChatController(NewSettings(), input => FastClient(input, transport), attempt =>
        {
            lock (attempts) attempts.Add(attempt);
            return TimeSpan.FromMilliseconds(10);
        });
        int reconnected = 0;
        youTube.Reconnected += () => Interlocked.Increment(ref reconnected);
        youTube.SetAutoReconnect(true);

        Assert.True(youTube.Connect("https://youtu.be/abcdefghijk"));
        Assert.True(TestDirs.WaitFor(() => { lock (attempts) return attempts.Count >= 3; }, 5000));
        youTube.Disconnect();

        lock (attempts) Assert.Equal(new[] { 1, 2, 3 }, attempts.Take(3));
        Assert.Equal(0, Volatile.Read(ref reconnected));
    }

    [Fact]
    public void YouTube_chat_that_delivers_a_message_still_counts_as_connected()
    {
        var transport = new ScriptTransport(() => Page("PAGE"))
            .On("PAGE", Chat("C1"))
            .On("C1", Chat("C2", actions: Say("m1", "@alice", "hello")))
            .On("C2", Chat("C2"));
        var client = FastClient("@someone", transport);
        int connected = 0;
        client.Connected += () => Interlocked.Increment(ref connected);
        client.Start();
        try
        {
            Assert.True(TestDirs.WaitFor(() => Volatile.Read(ref connected) == 1, 3000));
        }
        finally
        {
            client.Stop();
            client.Wait(3000);
        }
    }

    // ---- Controller: a reconnect that throws must close, not hang ----------------
    //
    // An exception from the connection factory (or Start) inside the retry
    // task was lost: nothing ran, nothing waited, but the controller still
    // wanted the connection and never raised ConnectionClosed, so the UI
    // kept both buttons disabled.

    [Fact]
    public void A_reconnect_that_throws_closes_the_connection()
    {
        var connections = new List<FakeConnection>();
        using var twitch = new TwitchChatController(NewSettings(), _ =>
        {
            lock (connections)
            {
                if (connections.Count > 0) throw new InvalidOperationException("no sockets left");
                var connection = new FakeConnection();
                connections.Add(connection);
                return connection;
            }
        }, _ => TimeSpan.FromMilliseconds(10), NoEmotes);
        var status = new List<string>();
        var closed = new ManualResetEventSlim();
        twitch.StatusChanged += s => { lock (status) status.Add(s); };
        twitch.ConnectionClosed += closed.Set;
        twitch.SetAutoReconnect(true);
        Assert.True(twitch.Connect("chan"));

        connections[0].Drop();

        Assert.True(closed.Wait(3000));
        Assert.False(twitch.IsConnected);
        lock (status) Assert.Contains(status, s => s.StartsWith("Error: could not reconnect to #chan", StringComparison.Ordinal));
        Assert.False(twitch.ShouldConnectOnStartup);
    }

    // ---- Controller: Disconnect during "Connection lost" keeps "Disconnected." ----
    //
    // A Disconnect landing after the cancellation check but before the
    // "Connection lost. Reconnecting..." status closed first; the stale
    // status then replaced "Disconnected." on screen.

    [Fact]
    public void Disconnect_while_announcing_a_reconnect_closes_after_the_announcement()
    {
        var connection = new FakeConnection();
        using var twitch = new TwitchChatController(NewSettings(), _ => connection,
            _ => TimeSpan.FromSeconds(5), NoEmotes);
        var order = new List<string>();
        var closed = new ManualResetEventSlim();
        twitch.StatusChanged += s => { lock (order) order.Add(s); };
        twitch.ConnectionClosed += () => { lock (order) order.Add("closed"); closed.Set(); };
        twitch.Reconnecting += (_, _) =>
        {
            // The user clicks Disconnect right now (the UI runs it off its thread).
            Task.Run(twitch.Disconnect);
            closed.Wait(300);
        };
        twitch.SetAutoReconnect(true);
        Assert.True(twitch.Connect("chan"));

        connection.Drop();

        Assert.True(closed.Wait(3000));
        lock (order) Assert.Equal("closed", order[^1]);
        Assert.False(twitch.IsConnected);
    }

    // ---- Twitch: a space or comma in the channel joins other channels ----------
    //
    // "foo bar" went out as "JOIN #foo bar" (joins #foo, "bar" is a key)
    // and "a,b" as "JOIN #a,b" (joins two channels). The client now refuses
    // such a name before connecting, and the controller does not retry it.

    [Theory]
    [InlineData("foo bar")]
    [InlineData("a,b")]
    [InlineData("#a,#b")]
    public void Twitch_channel_with_a_space_or_comma_is_refused_without_connecting(string typed)
    {
        var client = new TwitchIrcClient(typed);
        var status = new List<string>();
        int disconnected = 0;
        client.Status += s => { lock (status) status.Add(s); };
        client.Disconnected += () => Interlocked.Increment(ref disconnected);

        client.Start();

        Assert.True(client.Wait(3000));
        Assert.Equal(1, disconnected);
        Assert.False(((IChatConnection)client).ShouldRetry);
        lock (status) Assert.StartsWith("Error: ", Assert.Single(status));
        Assert.Contains("is not a Twitch channel name", status[0]);
    }

    [Fact]
    public void Twitch_controller_closes_a_refused_channel_even_with_auto_reconnect()
    {
        var settings = NewSettings();
        using var twitch = new TwitchChatController(settings, fetchEmotes: NoEmotes, backoff: _ => TimeSpan.FromMilliseconds(10));
        var closed = new ManualResetEventSlim();
        int reconnecting = 0;
        twitch.ConnectionClosed += closed.Set;
        twitch.Reconnecting += (_, _) => Interlocked.Increment(ref reconnecting);
        twitch.SetAutoReconnect(true);

        Assert.True(twitch.Connect("foo bar"));

        Assert.True(closed.Wait(3000));
        Assert.Equal(0, reconnecting);
        Assert.False(twitch.IsConnected);
    }

    [Theory]
    [InlineData("#Shroud")]
    [InlineData("some_user_42")]
    public void Twitch_channel_names_twitch_allows_are_still_accepted(string typed)
    {
        // Only checks the name; Start() is never called.
        Assert.Matches("^[a-z0-9_]+$", new TwitchIrcClient(typed).Channel);
    }

    // ---- YouTube: a video link resumes after a stray empty reply without a canonical link ----
    //
    // Resuming compared the page's canonical video id with the last one. A
    // page without a canonical link gave null, so the chat was read as new:
    // messages sent in the gap were taken as history and never spoken, even
    // though the video link itself names the video.

    [Fact]
    public void Video_link_resumes_after_a_stray_empty_reply_when_the_page_has_no_canonical_link()
    {
        string page = System.Text.RegularExpressions.Regex.Replace(Page("PAGE"), "<link rel=\"canonical\"[^>]*>", "");
        Assert.DoesNotContain("canonical", page);
        var transport = new ScriptTransport(() => page)
            .On("PAGE",
                Chat("C1", actions: Say("m1", "@alice", "old")),
                Chat("R1", actions: new[] { Say("m2", "@bob", "before"), Say("m3", "@carol", "in the gap") }))
            .On("C1", Chat("C2", actions: Say("m2", "@bob", "before")))
            .On("C2", Chat(null))                                       // the stray reply
            .On("R1", Chat("R2", actions: Say("m4", "@dave", "after")))
            .On("R2", Chat("R2"));
        var client = FastClient("https://youtu.be/abcdefghijk", transport);
        var said = new List<string>();
        client.Message += m => { lock (said) said.Add($"{m.Nick}: {m.Text}"); };
        client.Start();
        try
        {
            Assert.True(TestDirs.WaitFor(() => { lock (said) return said.Count >= 2 && said[^1] == "dave: after"; }, 3000));
            lock (said) Assert.Equal(new[] { "bob: before", "carol: in the gap", "dave: after" }, said);
        }
        finally
        {
            client.Stop();
            client.Wait(3000);
        }
    }
}
