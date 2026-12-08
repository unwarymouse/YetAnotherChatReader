using Yacr.Core.Twitch;

namespace Yacr.Core.Chat;

/// <summary>One connection to a chat (a Twitch channel, a YouTube
/// stream). It is used once: after <see cref="Disconnected"/> a new
/// connection is needed.</summary>
public interface IChatConnection
{
    bool IsRunning { get; }

    /// <summary>False when the connection ended for a reason that trying
    /// again cannot fix (no such channel, a video without chat).</summary>
    bool ShouldRetry => true;

    /// <summary>The server asked for a reconnect (e.g. Twitch maintenance),
    /// so reconnect even when auto reconnect is off.</summary>
    bool ServerRequestedReconnect => false;

    event Action<IrcChatMessage>? Message;
    event Action<string>? Status;

    /// <summary>A moderator removed messages.</summary>
    event Action<ChatModeration>? Moderation;

    /// <summary>The chat has been joined.</summary>
    event Action? Connected;

    /// <summary>The connection ended, for any reason. Raised once.</summary>
    event Action? Disconnected;

    void Start();

    void Stop();

    /// <summary>Wait for the connection to finish closing.</summary>
    bool Wait(int milliseconds);
}
