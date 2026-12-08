using Xunit;
using Yacr.Core.Chat;
using Yacr.Core.Settings;
using Yacr.Core.Twitch;
using Yacr.Core.YouTube;
using static Yacr.Tests.YouTubeFixtures;

namespace Yacr.Tests;

public class YouTubeChatTests
{
    /// <summary>Replies in order; the last one of each kind repeats.</summary>
    private sealed class FakeTransport : IYouTubeTransport
    {
        private readonly Queue<Func<string>> _pages = new();
        private readonly Queue<Func<string>> _chats = new();
        public readonly List<string> PageUrls = new();
        public readonly List<string> Tokens = new();
        public string? ClientVersion;
        public bool Disposed;

        public FakeTransport Pages(params Func<string>[] replies)
        {
            foreach (var r in replies) _pages.Enqueue(r);
            return this;
        }

        public FakeTransport Chats(params Func<string>[] replies)
        {
            foreach (var r in replies) _chats.Enqueue(r);
            return this;
        }

        private static Func<string> Next(Queue<Func<string>> queue)
        {
            lock (queue) return queue.Count > 1 ? queue.Dequeue() : queue.Peek();
        }

        public Task<string> GetPageAsync(string url, CancellationToken cancel)
        {
            lock (PageUrls) PageUrls.Add(url);
            try
            {
                return Task.FromResult(Next(_pages)());
            }
            catch (Exception ex)
            {
                return Task.FromException<string>(ex);
            }
        }

        public Task<string> GetChatAsync(string clientVersion, string continuation, CancellationToken cancel)
        {
            ClientVersion = clientVersion;
            lock (Tokens) Tokens.Add(continuation);
            try
            {
                return Task.FromResult(Next(_chats)());
            }
            catch (Exception ex)
            {
                return Task.FromException<string>(ex);
            }
        }

        public string[] TokensNow() { lock (Tokens) return Tokens.ToArray(); }

        public int PageCount { get { lock (PageUrls) return PageUrls.Count; } }

        public void Dispose() => Disposed = true;
    }

    private sealed class Run : IDisposable
    {
        public readonly YouTubeChatClient Client;
        public readonly List<string> Said = new();
        public readonly List<string> Status = new();
        public readonly List<ChatModeration> Removed = new();
        public readonly List<string> Ids = new();
        public int Connected;
        public int Disconnected;

        public Run(string input, FakeTransport transport)
        {
            Client = new YouTubeChatClient(input, transport, TimeSpan.FromMilliseconds(5),
                TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(5));
            Client.Message += m => { lock (Said) Said.Add($"{m.Nick}: {m.Text}"); };
            Client.Status += s => { lock (Status) Status.Add(s); };
            Client.Moderation += m => { lock (Removed) Removed.Add(m); };
            Client.Message += m => { lock (Ids) Ids.Add(m.Id); };
            Client.Connected += () => Interlocked.Increment(ref Connected);
            Client.Disconnected += () => Interlocked.Increment(ref Disconnected);
            Client.Start();
        }

        public string[] SaidNow() { lock (Said) return Said.ToArray(); }

        public string[] StatusNow() { lock (Status) return Status.ToArray(); }

        public bool WaitForStatus(string start) =>
            TestDirs.WaitFor(() => StatusNow().Any(s => s.StartsWith(start, StringComparison.Ordinal)), 3000);

        public bool WaitForEnd() => TestDirs.WaitFor(() => Volatile.Read(ref Disconnected) == 1, 3000);

        public void Dispose()
        {
            Client.Stop();
            Client.Wait(3000);
        }
    }

    private static Func<string> Throws(Exception ex) => () => throw ex;

    [Fact]
    public void Chat_history_is_skipped_and_new_messages_arrive_once()
    {
        var transport = new FakeTransport()
            .Pages(() => Page("PAGE"))
            .Chats(
                () => Chat("TOP1", allMessages: "ALL", actions: Say("m1", "@alice", "old one")),
                () => Chat("ALL1", actions: new[] { Say("m1", "@alice", "old one"), Say("m2", "@bob", "old two") }),
                () => Chat("ALL2", actions: new[] { Say("m2", "@bob", "old two"), Say("m3", "@carol", "fresh") }),
                () => Chat("ALL3", actions: Say("m3", "@carol", "fresh")),
                () => Chat("ALL3"));
        using var run = new Run("@someone", transport);

        Assert.True(TestDirs.WaitFor(() => transport.TokensNow().Length >= 6, 3000));
        Assert.Equal(new[] { "carol: fresh" }, run.SaidNow());
        Assert.Equal(new[] { "PAGE", "ALL", "ALL1", "ALL2", "ALL3" }, transport.TokensNow().Take(5));
        Assert.Equal("https://www.youtube.com/@someone/live", transport.PageUrls[0]);
        Assert.Equal("2.20990101.00.00", transport.ClientVersion);
        Assert.Contains("Connected to YouTube chat: My stream", run.StatusNow());
        Assert.Equal(1, run.Connected);
        Assert.True(run.Client.IsRunning);
    }

    [Fact]
    public void Moderator_removals_are_raised_with_the_message_id_or_the_author_name()
    {
        var old = Say("m1", "@Bad Actor", "old spam");
        old["addChatItemAction"]!["item"]!["liveChatTextMessageRenderer"]!["authorExternalChannelId"] = "UCbad";
        var transport = new FakeTransport()
            .Pages(() => Page("PAGE"))
            .Chats(
                () => Chat("C1", actions: old),
                () => Chat("C2", actions: new[]
                {
                    Say("m2", "@alice", "hi"),
                    new System.Text.Json.Nodes.JsonObject
                    {
                        ["removeChatItemAction"] = new System.Text.Json.Nodes.JsonObject { ["targetItemId"] = "m2" },
                    },
                    new System.Text.Json.Nodes.JsonObject
                    {
                        ["removeChatItemByAuthorAction"] = new System.Text.Json.Nodes.JsonObject { ["externalChannelId"] = "UCbad" },
                    },
                    new System.Text.Json.Nodes.JsonObject
                    {
                        ["removeChatItemByAuthorAction"] = new System.Text.Json.Nodes.JsonObject { ["externalChannelId"] = "UCunknown" },
                    },
                }),
                () => Chat("C2"));
        using var run = new Run("@someone", transport);

        Assert.True(TestDirs.WaitFor(() => { lock (run.Removed) return run.Removed.Count >= 2; }, 3000));
        lock (run.Removed)
            Assert.Equal(new[]
            {
                new ChatModeration(ChatModerationKind.DeleteMessage, "m2"),
                new ChatModeration(ChatModerationKind.ClearUser, "Bad_Actor"),
            }, run.Removed.Take(2));
        lock (run.Ids) Assert.Equal(new[] { "m2" }, run.Ids);
    }

    [Fact]
    public void A_channel_that_is_not_live_is_waited_for()
    {
        var transport = new FakeTransport()
            .Pages(() => Page(null), () => Page(null), () => Page("PAGE"))
            .Chats(() => Chat("C1"), () => Chat("C2", actions: Say("m1", "@alice", "we are live")), () => Chat("C2"));
        using var run = new Run("@someone", transport);

        Assert.True(run.WaitForStatus("@someone is not live. Waiting"));
        Assert.True(TestDirs.WaitFor(() => run.SaidNow().Length == 1, 3000));
        Assert.Equal(new[] { "alice: we are live" }, run.SaidNow());
        Assert.Single(run.StatusNow(), s => s.StartsWith("@someone is not live", StringComparison.Ordinal));
        Assert.Equal(1, run.Connected);
    }

    [Fact]
    public void When_a_stream_ends_the_channel_is_followed_to_the_next_one()
    {
        var transport = new FakeTransport()
            .Pages(() => Page("FIRST"), () => Page(null), () => Page("SECOND", title: "Part two"))
            .Chats(
                () => Chat("A1", actions: Say("m1", "@alice", "old")),
                () => Chat(null),
                () => Chat("B1", actions: Say("m1", "@alice", "old")),
                () => Chat("B2", actions: Say("m9", "@bob", "second stream")),
                () => Chat("B2"));
        using var run = new Run("@someone", transport);

        Assert.True(run.WaitForStatus("The live stream has ended. Waiting for @someone"));
        Assert.True(run.WaitForStatus("Connected to YouTube chat: Part two"));
        Assert.True(TestDirs.WaitFor(() => run.SaidNow().Length == 1, 3000));
        Assert.Equal(new[] { "bob: second stream" }, run.SaidNow());
        Assert.Equal(0, run.Disconnected);
        Assert.Equal(1, run.Connected);
    }

    [Fact]
    public void A_video_link_ends_with_its_stream()
    {
        // Once over, the page no longer offers a live chat.
        var transport = new FakeTransport().Pages(() => Page("PAGE"), () => Page(null))
            .Chats(() => Chat("C1"), () => Chat(null));
        using var run = new Run("https://youtu.be/abcdefghijk", transport);

        Assert.True(run.WaitForEnd());
        Assert.Equal("https://www.youtube.com/watch?v=abcdefghijk", transport.PageUrls[0]);
        Assert.Equal("The live stream has ended.", run.StatusNow()[^1]);
        Assert.False(run.Client.ShouldRetry);
        Assert.Equal(2, transport.PageCount);
    }

    [Fact]
    public void A_stray_empty_reply_does_not_end_a_stream_that_is_still_live()
    {
        var transport = new FakeTransport()
            .Pages(() => Page("PAGE"))
            .Chats(
                () => Chat("C1", actions: Say("m1", "@alice", "old")),
                () => Chat("C2", actions: Say("m2", "@bob", "before")),
                () => Chat(null),                                   // the stray reply
                () => Chat("R1", actions: new[] { Say("m2", "@bob", "before"), Say("m3", "@carol", "in the gap") }),
                () => Chat("R2", actions: Say("m4", "@dave", "after")),
                () => Chat("R2"));
        using var run = new Run("https://youtu.be/abcdefghijk", transport);

        Assert.True(TestDirs.WaitFor(() => run.SaidNow().Length == 3, 3000));
        Assert.Equal(new[] { "bob: before", "carol: in the gap", "dave: after" }, run.SaidNow());
        Assert.DoesNotContain(run.StatusNow(), s => s.Contains("ended", StringComparison.Ordinal));
        Assert.True(run.Client.IsRunning);
        Assert.Equal(1, run.Connected);
    }

    [Fact]
    public void A_chat_that_keeps_stopping_at_once_gives_up_but_may_be_retried()
    {
        var transport = new FakeTransport().Pages(() => Page("PAGE")).Chats(() => Chat("C1"), () => Chat(null));
        using var run = new Run("https://youtu.be/abcdefghijk", transport);

        Assert.True(run.WaitForEnd());
        Assert.Equal("Error: YouTube keeps ending this chat right after it starts.", run.StatusNow()[^1]);
        Assert.True(run.Client.ShouldRetry);
    }

    [Fact]
    public void A_video_without_live_chat_is_an_error_that_is_not_retried()
    {
        using var run = new Run("https://youtu.be/abcdefghijk", new FakeTransport().Pages(() => Page(null)));

        Assert.True(run.WaitForEnd());
        Assert.StartsWith("Error: that video has no live chat", run.StatusNow()[^1]);
        Assert.False(run.Client.ShouldRetry);
        Assert.Equal(0, run.Connected);
    }

    [Fact]
    public void An_unknown_channel_is_an_error_that_is_not_retried()
    {
        var transport = new FakeTransport().Pages(Throws(new YouTubeNotFoundException("x")));
        using var run = new Run("@nobody", transport);

        Assert.True(run.WaitForEnd());
        Assert.Equal("Error: YouTube has no @nobody.", run.StatusNow()[^1]);
        Assert.False(run.Client.ShouldRetry);
        Assert.Equal(1, transport.PageCount);
    }

    [Fact]
    public void Text_that_is_not_a_channel_is_refused_without_a_request()
    {
        var transport = new FakeTransport();
        using var run = new Run("two words", transport);

        Assert.True(run.WaitForEnd());
        Assert.StartsWith("Error: enter a YouTube channel handle", run.StatusNow()[^1]);
        Assert.False(run.Client.ShouldRetry);
        Assert.Equal(0, transport.PageCount);
    }

    [Fact]
    public void A_page_that_cannot_be_read_ends_the_connection_but_may_be_retried()
    {
        using var run = new Run("@someone", new FakeTransport().Pages(() => "<html>consent</html>"));

        Assert.True(run.WaitForEnd());
        Assert.StartsWith("Error: YouTube sent a page the app could not read", run.StatusNow()[^1]);
        Assert.True(run.Client.ShouldRetry);
    }

    [Fact]
    public void A_failed_request_is_tried_again()
    {
        var transport = new FakeTransport()
            .Pages(Throws(new HttpRequestException("down")), () => Page("PAGE"))
            .Chats(
                () => Chat("C1"),
                Throws(new HttpRequestException("blip")),
                Throws(new TaskCanceledException("timeout")),
                () => Chat("C2", actions: Say("m1", "@alice", "made it")),
                () => Chat("C2"));
        using var run = new Run("@someone", transport);

        Assert.True(TestDirs.WaitFor(() => run.SaidNow().Length == 1, 3000));
        Assert.Equal(0, run.Disconnected);
        Assert.DoesNotContain(run.StatusNow(), s => s.StartsWith("Error", StringComparison.Ordinal));
    }

    [Fact]
    public void Repeated_failures_end_the_connection_and_may_be_retried()
    {
        var transport = new FakeTransport()
            .Pages(() => Page("PAGE"))
            .Chats(() => Chat("C1"), Throws(new HttpRequestException("the network is gone")));
        using var run = new Run("@someone", transport);

        Assert.True(run.WaitForEnd());
        Assert.Equal("Error: HttpRequestException: the network is gone", run.StatusNow()[^1]);
        Assert.True(run.Client.ShouldRetry);
        Assert.Equal(4, transport.TokensNow().Length);          // the join, then three tries
        Assert.False(run.Client.IsRunning || !run.Client.Wait(1000));
    }

    [Fact]
    public void Stopping_is_quiet_and_prompt()
    {
        var transport = new FakeTransport().Pages(() => Page("PAGE")).Chats(() => Chat("C1"));
        using var run = new Run("@someone", transport);
        Assert.True(run.WaitForStatus("Connected"));

        run.Client.Stop();

        Assert.True(run.Client.Wait(3000));
        Assert.Equal(1, run.Disconnected);
        Assert.DoesNotContain(run.StatusNow(), s => s.StartsWith("Error", StringComparison.Ordinal));
        Assert.False(transport.Disposed);                        // a transport passed in is the caller's
    }

    // ---- Controller ------------------------------------------------------

    private sealed class FakeChat : IChatConnection
    {
        public FakeChat(string input) => Input = input;

        public string Input { get; }
        public bool IsRunning { get; private set; }
        public bool ShouldRetry { get; set; } = true;
        public event Action<IrcChatMessage>? Message;
        public event Action<string>? Status;
        public event Action<ChatModeration>? Moderation { add { } remove { } }
        public event Action? Connected;
        public event Action? Disconnected;

        public void Start() => IsRunning = true;

        public void Stop() => End();

        public bool Wait(int milliseconds) => true;

        public void End()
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
        public readonly SettingsStore Settings = new(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
        public readonly List<FakeChat> Connections = new();
        public readonly List<string> Status = new();
        public readonly List<string> Events = new();
        public readonly YouTubeChatController YouTube;

        public Rig()
        {
            YouTube = new YouTubeChatController(Settings, input =>
            {
                var connection = new FakeChat(input);
                lock (Connections) Connections.Add(connection);
                return connection;
            }, _ => TimeSpan.FromMilliseconds(20));
            YouTube.StatusChanged += s => { lock (Status) Status.Add(s); };
            YouTube.ConnectionClosed += () => { lock (Events) Events.Add("closed"); };
            YouTube.Reconnected += () => { lock (Events) Events.Add("reconnected"); };
        }

        public FakeChat Last { get { lock (Connections) return Connections[^1]; } }

        public int Count { get { lock (Connections) return Connections.Count; } }

        public void Dispose() => YouTube.Dispose();
    }

    [Fact]
    public void The_controller_stores_what_was_typed_under_its_own_keys()
    {
        using var rig = new Rig();
        Assert.False(rig.YouTube.Connect("   "));
        Assert.True(rig.YouTube.Connect("  https://youtu.be/AbCdEfGhIjK "));

        Assert.Equal("https://youtu.be/AbCdEfGhIjK", rig.Last.Input);
        Assert.Equal("https://youtu.be/AbCdEfGhIjK", rig.YouTube.SavedChannel);
        Assert.Equal("https://youtu.be/AbCdEfGhIjK", rig.Settings.GetStr("youtube_channel", ""));
        Assert.True(rig.Settings.GetBool("youtube_was_connected", false));
        Assert.DoesNotContain("youtube_was_connected", rig.Settings.ExportJson());
        Assert.Equal("", rig.Settings.GetStr("twitch_channel", ""));
        Assert.True(rig.YouTube.IsConnected);

        rig.YouTube.Disconnect();
        Assert.False(rig.Settings.GetBool("youtube_was_connected", true));
        Assert.Equal(new[] { "closed" }, rig.Events);
    }

    [Fact]
    public void A_lost_connection_is_replaced_when_auto_reconnect_is_on()
    {
        using var rig = new Rig();
        rig.YouTube.SetAutoReconnect(true);
        rig.YouTube.Connect("@someone");
        rig.Last.Join();

        rig.Last.End();

        Assert.True(TestDirs.WaitFor(() => rig.Count == 2, 3000));
        rig.Last.Join();
        Assert.Contains("Connection lost. Reconnecting to @someone in 1 s (attempt 1)...", rig.Status);
        Assert.Equal(new[] { "reconnected" }, rig.Events);
        Assert.True(rig.Settings.GetBool(ChatSourceController.AutoReconnectKey, false));
    }

    [Fact]
    public void A_connection_that_says_not_to_retry_is_not_replaced()
    {
        using var rig = new Rig();
        rig.YouTube.SetAutoReconnect(true);
        rig.YouTube.Connect("@nobody");

        rig.Last.ShouldRetry = false;
        rig.Last.End();

        Assert.Equal(new[] { "closed" }, rig.Events);
        Thread.Sleep(80);
        Assert.Equal(1, rig.Count);
        Assert.False(rig.YouTube.IsConnected);
    }

    /// <summary>Talks to the real service. Off unless YACR_LIVE_YOUTUBE=1
    /// (join only) or 2 (also wait for a new message).</summary>
    [Fact]
    public void Live_chat_is_joined_without_a_login()
    {
        string? mode = Environment.GetEnvironmentVariable("YACR_LIVE_YOUTUBE");
        if (mode != "1" && mode != "2") return;

        var client = new YouTubeChatClient("@LofiGirl");
        var status = new List<string>();
        int messages = 0;
        client.Status += s => { lock (status) status.Add(s); };
        client.Message += _ => Interlocked.Increment(ref messages);
        client.Start();
        try
        {
            Assert.True(TestDirs.WaitFor(() =>
            {
                lock (status) return status.Any(s => s.StartsWith("Connected", StringComparison.Ordinal)
                                                     || s.StartsWith("Error", StringComparison.Ordinal));
            }, 30000));
            lock (status) Assert.StartsWith("Connected to YouTube chat", status[^1]);
            Assert.True(client.IsRunning);
            // Chat can be quiet for minutes, so a new message is only required on request.
            if (mode == "2")
                Assert.True(TestDirs.WaitFor(() => Volatile.Read(ref messages) > 0, 240000), "no new chat messages arrived");
        }
        finally
        {
            client.Stop();
            Assert.True(client.Wait(5000));
        }
    }
}
