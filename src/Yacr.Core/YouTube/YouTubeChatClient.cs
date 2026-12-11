using Yacr.Core.Chat;
using Yacr.Core.Twitch;

namespace Yacr.Core.YouTube;

/// <summary>Reads a YouTube live chat with no login, the way the
/// YouTube web page does: load the stream's page, take the chat token
/// from it, then ask the chat endpoint for new messages every couple of
/// seconds. Given a channel it waits for the channel to go live and
/// follows it from one stream to the next; given a video link it reads
/// that one stream.</summary>
public sealed class YouTubeChatClient : IChatConnection
{
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(2);

    /// <summary>How often a channel that is not live is checked.</summary>
    public static readonly TimeSpan DefaultLiveCheckInterval = TimeSpan.FromSeconds(30);

    /// <summary>Tries per request before the connection counts as lost.</summary>
    private const int MaxAttempts = 3;

    /// <summary>Message ids kept to recognise repeats.</summary>
    private const int MaxRemembered = 5000;

    /// <summary>A chat read with fewer polls than this "stopped quickly".</summary>
    private const int QuickStopPolls = 5;

    /// <summary>Quick stops in a row, with the page still live, before giving up.</summary>
    private const int MaxQuickStops = 3;

    private readonly string _input;
    private readonly IYouTubeTransport _transport;
    private readonly bool _ownsTransport;
    private readonly TimeSpan _pollInterval;
    private readonly TimeSpan _liveCheckInterval;
    private readonly TimeSpan _retryDelay;
    private readonly CancellationTokenSource _cancel = new();
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly Queue<string> _seenOrder = new();
    private readonly Dictionary<string, string> _authors = new(StringComparer.Ordinal);
    private readonly object _startGate = new();
    private Task? _task;
    private volatile bool _stop;
    private bool _connectedRaised;

    public YouTubeChatClient(string input, IYouTubeTransport? transport = null, TimeSpan? pollInterval = null,
        TimeSpan? liveCheckInterval = null, TimeSpan? retryDelay = null)
    {
        _input = input;
        _ownsTransport = transport is null;
        _transport = transport ?? new YouTubeTransport();
        _pollInterval = pollInterval ?? DefaultPollInterval;
        _liveCheckInterval = liveCheckInterval ?? DefaultLiveCheckInterval;
        _retryDelay = retryDelay ?? TimeSpan.FromSeconds(3);
    }

    public bool IsRunning => _task is { IsCompleted: false };

    public bool ShouldRetry { get; private set; } = true;

    public event Action<IrcChatMessage>? Message;
    public event Action<string>? Status;
    public event Action<ChatModeration>? Moderation;
    public event Action? Connected;
    public event Action? Disconnected;

    public void Start()
    {
        lock (_startGate) _task ??= Task.Run(RunAsync);
    }

    public void Stop()
    {
        _stop = true;
        _cancel.Cancel();
    }

    public bool Wait(int milliseconds)
    {
        try
        {
            return _task?.Wait(milliseconds) ?? true;
        }
        catch (AggregateException)
        {
            return true;
        }
    }

    private async Task RunAsync()
    {
        var cancel = _cancel.Token;
        try
        {
            if (YouTubeTarget.Parse(_input) is not { } target)
            {
                Fail("Error: enter a YouTube channel handle such as @name, or paste a channel or video link.");
                return;
            }

            bool waitingAnnounced = false;
            bool chatStopped = false;                 // the last chat read ended; is the stream over?
            int quickStops = 0;
            string? lastVideoId = null;
            while (true)
            {
                cancel.ThrowIfCancellationRequested();
                YouTubePageInfo page;
                try
                {
                    page = YouTubePage.Parse(await WithRetriesAsync(
                        () => _transport.GetPageAsync(target.Url, cancel), cancel).ConfigureAwait(false));
                }
                catch (YouTubeNotFoundException)
                {
                    Fail($"Error: YouTube has no {target.Label}.");
                    return;
                }

                if (page.Continuation is null)
                {
                    if (!page.HasPageData)
                    {
                        Status?.Invoke("Error: YouTube sent a page the app could not read " +
                                       "(it may be asking for consent or a sign-in).");
                        return;
                    }
                    if (chatStopped)
                    {
                        // The page agrees: the stream is over.
                        chatStopped = false;
                        quickStops = 0;
                        if (!target.FollowsChannel)
                        {
                            Fail("The live stream has ended.");
                            return;
                        }
                        Status?.Invoke($"The live stream has ended. Waiting for {target.Label} to go live again...");
                        waitingAnnounced = true;
                        await Task.Delay(_liveCheckInterval, cancel).ConfigureAwait(false);
                        continue;
                    }
                    if (!target.FollowsChannel)
                    {
                        Fail("Error: that video has no live chat (it is not live, or its chat is off).");
                        return;
                    }
                    if (!waitingAnnounced)
                    {
                        Status?.Invoke($"{target.Label} is not live. Waiting for the stream to start...");
                        waitingAnnounced = true;
                    }
                    RaiseConnected();
                    await Task.Delay(_liveCheckInterval, cancel).ConfigureAwait(false);
                    continue;
                }

                if (chatStopped && quickStops >= MaxQuickStops)
                {
                    // The page keeps offering a chat that stops at once: treat it as over.
                    // Not Fail(): auto reconnect may try again later, by design.
                    Status?.Invoke("Error: YouTube keeps ending this chat right after it starts.");
                    return;
                }

                // After a stop with the page still live, carry on: messages
                // sent in the gap are new, not history.
                // A video link already names its video, for a page without a canonical link.
                string? videoId = page.VideoId ?? (target.FollowsChannel ? null : target.Id);
                bool resume = chatStopped && videoId is not null && videoId == lastVideoId;
                lastVideoId = videoId;
                int polls = await ReadChatAsync(page, resume, cancel).ConfigureAwait(false);
                waitingAnnounced = false;
                quickStops = polls >= QuickStopPolls ? 0 : quickStops + 1;

                // A reply without chat usually means the stream ended, but
                // YouTube can also send one by mistake: ask the page.
                chatStopped = true;
                await Task.Delay(_retryDelay, cancel).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (_stop)
        {
            // Asked to stop.
        }
        catch (Exception ex)
        {
            if (!_stop) Status?.Invoke($"Error: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (_ownsTransport) _transport.Dispose();
            Disconnected?.Invoke();
        }
    }

    /// <summary>Read one stream's chat until the chat stops. Returns how
    /// many polls came back after joining.</summary>
    /// <param name="resume">Pick up the same stream after a stop: the
    /// messages already seen stay seen, and the rest are spoken.</param>
    private async Task<int> ReadChatAsync(YouTubePageInfo page, bool resume, CancellationToken cancel)
    {
        if (!resume)
        {
            _seen.Clear();
            _seenOrder.Clear();
        }

        Task<YouTubeChatBatch> FetchAsync(string continuation) => WithRetriesAsync(async () =>
        {
            string body = await _transport.GetChatAsync(page.ClientVersion, continuation, cancel).ConfigureAwait(false);
            try
            {
                return YouTubeChatParser.Parse(body);
            }
            catch (System.Text.Json.JsonException ex)
            {
                // A throttle page or a cut-off reply: worth another try,
                // not the end of the connection.
                throw new IOException("YouTube sent a reply that is not chat data.", ex);
            }
        }, cancel);

        // Joining: whatever is in chat already is history, not news. The
        // page's token is for "Top chat", which hides some messages; move
        // to the view with everything.
        var batch = await FetchAsync(page.Continuation!).ConfigureAwait(false);
        if (!resume)
            History(batch);
        else if (batch.AllMessagesContinuation is null)
            Emit(batch);
        if (batch.AllMessagesContinuation is { } all)
        {
            batch = await FetchAsync(all).ConfigureAwait(false);
            if (resume) Emit(batch);
            else
                History(batch);
        }

        if (!resume)
        {
            Status?.Invoke(page.Title.Length > 0
                ? $"Connected to YouTube chat: {page.Title}"
                : "Connected to YouTube chat.");
        }
        // Connected (which resets the reconnect backoff) waits until the
        // chat has delivered a message or kept going: a chat that stops at
        // once must not reset it on every attempt.

        int polls = 0;
        while (batch.Continuation is { } next)
        {
            // YouTube suggests a wait meant for its push-driven page; asking sooner keeps speech prompt.
            var wait = batch.TimeoutMs > 0 && batch.TimeoutMs < _pollInterval.TotalMilliseconds
                ? TimeSpan.FromMilliseconds(batch.TimeoutMs)
                : _pollInterval;
            await Task.Delay(wait, cancel).ConfigureAwait(false);

            batch = await FetchAsync(next).ConfigureAwait(false);
            if (batch.Continuation != null) polls++;
            if (polls >= QuickStopPolls) RaiseConnected();
            Emit(batch);
        }
        return polls;
    }

    /// <summary>Note a batch's messages as already seen, without raising them.</summary>
    private void History(YouTubeChatBatch batch)
    {
        foreach (var old in batch.Messages)
        {
            Remember(old.Id);
            if (old.ChannelId.Length > 0) RememberAuthor(old.ChannelId, old.Author);
        }
    }

    /// <summary>Raise the batch's messages not seen before.</summary>
    private void Emit(YouTubeChatBatch batch)
    {
        foreach (var message in batch.Messages)
        {
            if (_stop) return;
            if (message.ChannelId.Length > 0) RememberAuthor(message.ChannelId, message.Author);
            if (!Remember(message.Id)) continue;
            RaiseConnected();
            Message?.Invoke(new IrcChatMessage(message.Author, message.Text, false, message.EmotesTag, message.Id));
        }
        foreach (var removal in batch.Removals ?? Array.Empty<YouTubeRemoval>())
        {
            if (!removal.ByAuthor)
                Moderation?.Invoke(new ChatModeration(ChatModerationKind.DeleteMessage, removal.Target));
            else if (_authors.TryGetValue(removal.Target, out var author))
                Moderation?.Invoke(new ChatModeration(ChatModerationKind.ClearUser, author));
        }
    }

    /// <summary>Removals by author name the author's channel id; this
    /// maps it back to the name their messages carry.</summary>
    private void RememberAuthor(string channelId, string author)
    {
        if (_authors.Count >= MaxRemembered && !_authors.ContainsKey(channelId)) _authors.Clear();
        _authors[channelId] = author;
    }

    /// <summary>False when the id was seen before.</summary>
    private bool Remember(string id)
    {
        if (!_seen.Add(id)) return false;
        _seenOrder.Enqueue(id);
        if (_seenOrder.Count > MaxRemembered) _seen.Remove(_seenOrder.Dequeue());
        return true;
    }

    /// <summary>Run a request, trying again after a network failure.</summary>
    private async Task<T> WithRetriesAsync<T>(Func<Task<T>> request, CancellationToken cancel)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return await request().ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancel.IsCancellationRequested && attempt < MaxAttempts
                                       && ex is HttpRequestException or IOException or TaskCanceledException)
            {
                await Task.Delay(_retryDelay, cancel).ConfigureAwait(false);
            }
        }
    }

    private void RaiseConnected()
    {
        if (_connectedRaised) return;
        _connectedRaised = true;
        Connected?.Invoke();
    }

    /// <summary>End with a message that trying again would only repeat.</summary>
    private void Fail(string message)
    {
        ShouldRetry = false;
        Status?.Invoke(message);
    }
}
