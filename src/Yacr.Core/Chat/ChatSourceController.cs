using Yacr.Core.Settings;
using Yacr.Core.Twitch;

namespace Yacr.Core.Chat;

/// <summary>Owns the connection to one chat source, re-raising its
/// events so the UI subscribes once. When auto reconnect is on it
/// replaces a connection that ended on its own.</summary>
public abstract class ChatSourceController : IDisposable
{
    /// <summary>One switch for every chat source. The key keeps the name
    /// it had when Twitch was the only source, so saved settings carry over.</summary>
    public const string AutoReconnectKey = "twitch_auto_reconnect";

    private readonly Func<string, IChatConnection> _connect;
    private readonly Func<int, TimeSpan> _backoff;
    private readonly string _channelKey;
    private readonly string _wasConnectedKey;
    private readonly object _gate = new();
    private IChatConnection? _client;
    private CancellationTokenSource? _retry;          // non-null while waiting to reconnect
    private string _channel = "";
    private bool _wantConnected;
    private bool _disposing;
    private int _attempt;

    /// <param name="keyPrefix">Settings prefix: "twitch" stores
    /// twitch_channel and twitch_was_connected.</param>
    /// <param name="connect">Makes a connection to a channel.</param>
    /// <param name="backoff">Wait before reconnect attempt N.</param>
    protected ChatSourceController(SettingsStore settings, string keyPrefix,
        Func<string, IChatConnection> connect, Func<int, TimeSpan>? backoff)
    {
        Settings = settings;
        _channelKey = keyPrefix + "_channel";
        _wasConnectedKey = keyPrefix + "_was_connected";
        _connect = connect;
        _backoff = backoff ?? DefaultBackoff;
        ReloadFromSettings();
    }

    protected SettingsStore Settings { get; }

    /// <summary>True while connected, connecting, or waiting to reconnect.</summary>
    public bool IsConnected
    {
        get
        {
            lock (_gate) return _client is { IsRunning: true } || _retry != null;
        }
    }

    /// <summary>Rejoin the channel when the connection ends on its own.</summary>
    public bool AutoReconnect { get; private set; }

    /// <summary>The channel last joined.</summary>
    public string SavedChannel => Settings.GetStr(_channelKey, "");

    /// <summary>True when the app should join <see cref="SavedChannel"/>
    /// as it starts: auto reconnect is on and the app was connected when
    /// it last closed.</summary>
    public bool ShouldConnectOnStartup =>
        AutoReconnect && Settings.GetBool(_wasConnectedKey, false) && SavedChannel.Length > 0;

    public event Action<IrcChatMessage>? MessageReceived;
    public event Action<string>? StatusChanged;

    /// <summary>A moderator removed messages.</summary>
    public event Action<ChatModeration>? ModerationReceived;

    /// <summary>The connection is over and will not be retried.</summary>
    public event Action? ConnectionClosed;

    /// <summary>A connection ended, whether or not it will be retried.</summary>
    public event Action? ConnectionEnded;

    /// <summary>The connection was lost; a new one starts after the delay.</summary>
    public event Action<int, TimeSpan>? Reconnecting;

    /// <summary>A replacement connection joined the channel.</summary>
    public event Action? Reconnected;

    /// <summary>Wait before reconnect attempt 1, 2, 3...: 2, 5, 10, 20,
    /// then 30 seconds.</summary>
    public static TimeSpan DefaultBackoff(int attempt) => TimeSpan.FromSeconds(attempt switch
    {
        <= 1 => 2,
        2 => 5,
        3 => 10,
        4 => 20,
        _ => 30,
    });

    /// <summary>What the user typed, in the form that is stored and joined.</summary>
    protected abstract string Normalize(string channel);

    /// <summary>The channel as status messages name it, e.g. "#shroud".</summary>
    protected abstract string Describe(string channel);

    /// <summary>A connection was just started by <see cref="Connect"/>.</summary>
    protected virtual void OnConnectStarted()
    {
    }

    /// <summary>A connection ended (it may be retried).</summary>
    protected virtual void OnConnectionEnded()
    {
    }

    public void ReloadFromSettings() => AutoReconnect = Settings.GetBool(AutoReconnectKey, false);

    public void SetAutoReconnect(bool on)
    {
        AutoReconnect = on;
        Settings.SetBool(AutoReconnectKey, on);
        if (!on && CancelRetry()) Close();            // was waiting to retry: give up now
    }

    /// <summary>Join <paramref name="channel"/>. False when already
    /// connected or the channel is blank.</summary>
    public bool Connect(string channel)
    {
        channel = Normalize(channel);
        lock (_gate)
        {
            if (_client is { IsRunning: true } || _retry != null) return false;
            if (channel.Length == 0) return false;

            Settings.SetStr(_channelKey, channel);
            Settings.SetBool(_wasConnectedKey, true);
            _channel = channel;
            _wantConnected = true;
            _attempt = 0;
            try
            {
                StartClient();
            }
            catch
            {
                // Not left "connecting" with nothing running.
                _wantConnected = false;
                Settings.SetBool(_wasConnectedKey, false);
                throw;
            }
        }
        OnConnectStarted();
        return true;
    }

    /// <summary>Create and start a connection. Call with the lock held.</summary>
    private void StartClient()
    {
        var client = _connect(_channel);
        // A stopped client can still be finishing a batch: drop it.
        client.Message += m => { if (IsLive(client)) MessageReceived?.Invoke(m); };
        client.Status += s => StatusChanged?.Invoke(s);
        client.Moderation += m => { if (IsLive(client)) ModerationReceived?.Invoke(m); };
        client.Connected += () => OnClientConnected(client);
        client.Disconnected += () => OnClientDisconnected(client);
        _client = client;
        try
        {
            client.Start();
        }
        catch
        {
            _client = null;
            throw;
        }
    }

    private bool IsLive(IChatConnection client)
    {
        lock (_gate) return _wantConnected && ReferenceEquals(_client, client);
    }

    private void OnClientConnected(IChatConnection client)
    {
        bool wasRetry;
        lock (_gate)
        {
            if (!ReferenceEquals(_client, client)) return;
            wasRetry = _attempt > 0;
            _attempt = 0;
        }
        if (wasRetry) Reconnected?.Invoke();
    }

    private void OnClientDisconnected(IChatConnection client)
    {
        int attempt = 0;
        TimeSpan delay = default;
        CancellationToken token = default;
        bool retry;
        lock (_gate)
        {
            if (!ReferenceEquals(_client, client)) return;
            _client = null;
            OnConnectionEnded();
            retry = _wantConnected && (AutoReconnect || client.ServerRequestedReconnect) && !_disposing && client.ShouldRetry;
            if (retry)
            {
                attempt = ++_attempt;
                delay = _backoff(attempt);
                _retry = new CancellationTokenSource();
                token = _retry.Token;
            }
        }

        ConnectionEnded?.Invoke();
        if (!retry)
        {
            Close();
            return;
        }

        // Under the lock, so a Disconnect clicked now waits for these and
        // its "closed" comes after them: a late "Reconnecting..." must not
        // replace "Disconnected." on screen.
        lock (_gate)
        {
            if (token.IsCancellationRequested) return;   // Disconnect was clicked meanwhile
            Reconnecting?.Invoke(attempt, delay);
            StatusChanged?.Invoke($"Connection lost. Reconnecting to {Describe(_channel)} in " +
                                  $"{Math.Ceiling(delay.TotalSeconds):0} s (attempt {attempt})...");
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            Exception? failure = null;
            string described = "";
            lock (_gate)
            {
                if (token.IsCancellationRequested || !_wantConnected) return;
                _retry?.Dispose();
                _retry = null;
                StatusChanged?.Invoke($"Reconnecting to {Describe(_channel)}...");
                try
                {
                    StartClient();
                }
                catch (Exception ex)
                {
                    // Nothing is running or waiting now. Stop wanting the
                    // connection here, under the lock, so a Connect that
                    // follows is not undone by this closing.
                    failure = ex;
                    described = Describe(_channel);
                    _wantConnected = false;
                    if (!_disposing) Settings.SetBool(_wasConnectedKey, false);
                }
            }
            if (failure != null)
            {
                // Closed, so the UI's Connect comes back instead of staying stuck.
                StatusChanged?.Invoke($"Error: could not reconnect to {described}: {failure.Message}");
                ConnectionClosed?.Invoke();
            }
        });
    }

    /// <summary>Stop waiting to reconnect. True when a retry was pending.</summary>
    private bool CancelRetry()
    {
        lock (_gate)
        {
            if (_retry is null) return false;
            _retry.Cancel();
            _retry.Dispose();
            _retry = null;
            return true;
        }
    }

    /// <summary>The connection is over for good.</summary>
    private void Close()
    {
        bool disposing;
        lock (_gate)
        {
            _wantConnected = false;
            disposing = _disposing;
        }
        // Closing the app is not "the user left the channel".
        if (!disposing) Settings.SetBool(_wasConnectedKey, false);
        ConnectionClosed?.Invoke();
    }

    /// <summary>Leave the channel and stay out.</summary>
    public void Disconnect()
    {
        IChatConnection? client;
        lock (_gate)
        {
            _wantConnected = false;
            client = _client;
        }
        bool wasWaiting = CancelRetry();
        if (client is { IsRunning: true })
        {
            client.Stop();                            // its Disconnected event does the closing
            client.Wait(3000);
        }
        else if (wasWaiting)
        {
            Close();
        }
    }

    /// <summary>Cut the current connection as if the network had failed
    /// (the app's self-test uses this to exercise auto reconnect).</summary>
    public void DropConnection()
    {
        IChatConnection? client;
        lock (_gate) client = _client;
        client?.Stop();
    }

    public virtual void Dispose()
    {
        lock (_gate) _disposing = true;
        Disconnect();
        GC.SuppressFinalize(this);
    }
}
