using Yacr.Core.Chat;
using Yacr.Core.Settings;

namespace Yacr.Core.Twitch;

/// <summary>The Twitch chat connection plus the third-party emote
/// fetch. Also holds the sticky speaker (the nick whose message was
/// spoken last), which every chat source shares.</summary>
public sealed class TwitchChatController : ChatSourceController
{
    private readonly HttpClient _http;
    private readonly Func<Task<EmoteFetchResult>> _fetchEmotes;
    private Task? _emoteTask;

    /// <param name="connect">Makes a connection to a channel (tests pass a fake).</param>
    /// <param name="backoff">Wait before reconnect attempt N.</param>
    /// <param name="fetchEmotes">Fetches the third-party emote sets (tests pass a stub).</param>
    public TwitchChatController(SettingsStore settings, Func<string, IChatConnection>? connect = null,
        Func<int, TimeSpan>? backoff = null, Func<Task<EmoteFetchResult>>? fetchEmotes = null)
        : base(settings, "twitch", connect ?? (channel => new TwitchIrcClient(channel)), backoff)
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("YetAnotherChatReader/1.0");
        _fetchEmotes = fetchEmotes ?? (() => EmoteFetcher.FetchAsync(_http));
    }

    /// <summary>The chatter whose run of messages is in progress (any
    /// source); reset per source by ChatCoordinator.ResetStickySpeaker.</summary>
    public string? LastSpokenNick { get; set; }

    public event Action<EmoteFetchResult>? EmotesUpdated;

    protected override string Normalize(string channel) => channel.Trim().TrimStart('#').Trim().ToLowerInvariant();

    protected override string Describe(string channel) => "#" + channel;

    protected override void OnConnectStarted() => RefreshEmotes();


    /// <summary>Start a background emote fetch; false when one is running.</summary>
    public bool RefreshEmotes()
    {
        if (_emoteTask is { IsCompleted: false }) return false;
        _emoteTask = Task.Run(async () =>
        {
            var result = await _fetchEmotes().ConfigureAwait(false);
            EmotesUpdated?.Invoke(result);
        });
        return true;
    }

    public void WaitForEmoteFetch(int timeoutMs = 5000)
    {
        try
        {
            _emoteTask?.Wait(timeoutMs);
        }
        catch (AggregateException)
        {
            // A failed fetch has nothing to wait for.
        }
    }

    public override void Dispose()
    {
        base.Dispose();
        WaitForEmoteFetch(2000);
        _http.Dispose();
    }
}
