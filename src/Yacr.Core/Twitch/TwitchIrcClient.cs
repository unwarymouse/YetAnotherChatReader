using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Yacr.Core.Chat;

namespace Yacr.Core.Twitch;

/// <summary>Reads one Twitch channel's chat anonymously over IRC/TLS
/// using a <c>justinfanNNNNN</c> nick, which Twitch accepts read-only
/// with no login.</summary>
public sealed partial class TwitchIrcClient : IChatConnection
{
    public const string Host = "irc.chat.twitch.tv";
    public const int Port = 6697;

    private readonly object _sendGate = new();
    private Thread? _thread;
    private TcpClient? _tcp;
    private volatile bool _stop;
    /// <summary>Cancelled by <see cref="Stop"/>: ends a connect or TLS
    /// handshake that is still running (before there is a socket to close).</summary>
    private readonly CancellationTokenSource _stopCancel = new();
    private volatile bool _timedOut;
    private long _lastReceivedTick;

    /// <summary>Silence after which we ask the server if it is still there.</summary>
    private static readonly TimeSpan PingAfter = TimeSpan.FromSeconds(60);

    /// <summary>Silence after which the connection is treated as dead.
    /// Without this a connection lost without a goodbye (sleep, cable,
    /// router) would sit there forever.</summary>
    private static readonly TimeSpan DeadAfter = TimeSpan.FromSeconds(120);

    public TwitchIrcClient(string channel) => Channel = channel.Trim().TrimStart('#').Trim().ToLowerInvariant();

    public string Channel { get; }
    public bool IsRunning => _thread is { IsAlive: true };

    /// <summary>False when the channel name is not one Twitch could have.</summary>
    public bool ShouldRetry { get; private set; } = true;

    /// <summary>A Twitch login: letters, digits and underscores. A space
    /// or comma would put a second channel (or a key) in the JOIN line.</summary>
    [GeneratedRegex("^[a-z0-9_]{1,25}$")]
    private static partial Regex ChannelRegex();

    public bool ServerRequestedReconnect { get; private set; }

    public event Action<IrcChatMessage>? Message;
    public event Action<string>? Status;
    public event Action<ChatModeration>? Moderation;
    public event Action? Connected;
    public event Action? Disconnected;

    public void Start()
    {
        if (_thread != null) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "TwitchIrc" };
        _thread.Start();
    }

    /// <summary>Ask the reader to stop; closing the socket unblocks its read.</summary>
    public void Stop()
    {
        _stop = true;
        try
        {
            _stopCancel.Cancel();
            _tcp?.Close();
        }
        catch (Exception)
        {
            // Already closed.
        }
    }

    public bool Wait(int milliseconds) => _thread?.Join(milliseconds) ?? true;

    private void Run()
    {
        try
        {
            if (!ChannelRegex().IsMatch(Channel))
            {
                // Refused before any connection: trying again cannot fix it.
                ShouldRetry = false;
                Status?.Invoke($"Error: \"{Channel}\" is not a Twitch channel name " +
                               "(letters, digits and underscores only).");
                return;
            }
            string nick = $"justinfan{Random.Shared.Next(10000, 100000)}";
            using var tcp = new TcpClient();
            _tcp = tcp;
            if (_stop) return;          // Stop came before the socket was published
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stopCancel.Token))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                tcp.ConnectAsync(Host, Port, timeout.Token).AsTask().GetAwaiter().GetResult();
            }

            using var ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false);
            // Bounded: a network that accepts the connection but never
            // finishes TLS (captive portal, proxy) would block forever.
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stopCancel.Token))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = Host }, timeout.Token)
                    .GetAwaiter().GetResult();
            }
            if (_stop) return;

            void Send(string line)
            {
                var bytes = Encoding.UTF8.GetBytes(line + "\r\n");
                lock (_sendGate)
                {
                    ssl.Write(bytes, 0, bytes.Length);
                    ssl.Flush();
                }
            }

            // Tags add the emotes=... tag (native emote stripping) and message
            // ids; commands add CLEARMSG / CLEARCHAT (moderator deletions).
            Send("CAP REQ :twitch.tv/tags twitch.tv/commands");
            Send("PASS SCHMOOPIIE");          // value is ignored for anonymous logins
            Send($"NICK {nick}");
            Send($"JOIN #{Channel}");
            Status?.Invoke($"Connected to #{Channel} as {nick}");
            // Connected is raised once the server confirms the JOIN (below),
            // so a server that accepts the socket and then drops it does not
            // reset the reconnect backoff every time.
            bool joined = false;

            // Keepalive: ping after a quiet minute, give up after two.
            _lastReceivedTick = Environment.TickCount64;
            using var keepalive = new Timer(_ =>
            {
                long quietMs = Environment.TickCount64 - Interlocked.Read(ref _lastReceivedTick);
                try
                {
                    if (quietMs > DeadAfter.TotalMilliseconds)
                    {
                        _timedOut = true;                  // the reader's error is a symptom, not the reason
                        Status?.Invoke("Error: the chat connection stopped responding.");
                        tcp.Close();                       // unblocks the read below
                    }
                    else if (quietMs > PingAfter.TotalMilliseconds)
                    {
                        Send("PING :yacr");
                    }
                }
                catch (Exception)
                {
                    // The connection is already going down; the reader reports it.
                }
            }, null, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(20));

            var decoder = Encoding.UTF8.GetDecoder();
            var buffer = new byte[4096];
            var chars = new char[Encoding.UTF8.GetMaxCharCount(buffer.Length)];
            var pending = new StringBuilder();
            while (!_stop)
            {
                int read = ssl.Read(buffer, 0, buffer.Length);
                if (read <= 0) break;
                Interlocked.Exchange(ref _lastReceivedTick, Environment.TickCount64);
                int count = decoder.GetChars(buffer, 0, read, chars, 0);
                pending.Append(chars, 0, count);

                while (!_stop)
                {
                    string text = pending.ToString();
                    int end = text.IndexOf("\r\n", StringComparison.Ordinal);
                    if (end < 0) break;
                    pending.Remove(0, end + 2);
                    string line = text[..end];
                    if (!joined && IsJoinConfirmation(line))
                    {
                        joined = true;
                        Connected?.Invoke();
                    }
                    if (CommandWord(line) == "RECONNECT")
                    {
                        // Twitch is about to close this connection for maintenance.
                        ServerRequestedReconnect = true;
                        Status?.Invoke("Twitch asked the app to reconnect (server maintenance).");
                    }
                    switch (IrcLineParser.Parse(line))
                    {
                        case IrcPing ping:
                            Send("PONG " + ping.Payload);
                            break;
                        case IrcChatMessage message:
                            Message?.Invoke(message);
                            break;
                        case ChatModeration moderation:
                            Moderation?.Invoke(moderation);
                            break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            if (!_stop && !_timedOut) Status?.Invoke($"Error: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            _tcp = null;
            Disconnected?.Invoke();
        }
    }

    /// <summary>The server's echo of our JOIN, or the end of the
    /// channel's NAMES list (366), which follows it.</summary>
    private bool IsJoinConfirmation(string line)
    {
        // The command word, not text anywhere in the line (chat could contain it).
        var parts = WithoutTags(line).Split(' ', 4);
        if (parts.Length < 3 || !parts[0].StartsWith(':')) return false;
        return (parts[1] == "JOIN" && parts[2] == $"#{Channel}") || parts[1] == "366";
    }

    private static string WithoutTags(string line)
    {
        if (!line.StartsWith('@')) return line;
        int space = line.IndexOf(' ');
        return space < 0 ? "" : line[(space + 1)..];
    }

    /// <summary>The IRC command of <paramref name="line"/> ("" if none).</summary>
    internal static string CommandWord(string line)
    {
        var parts = WithoutTags(line).Split(' ', 3);
        if (parts[0].StartsWith(':')) return parts.Length > 1 ? parts[1] : "";
        return parts[0];
    }
}
