using Yacr.Core.Chat;
using Yacr.Core.Settings;

namespace Yacr.Core.YouTube;

/// <summary>The YouTube chat connection. Stores what the user typed
/// under <c>youtube_channel</c>.</summary>
public sealed class YouTubeChatController : ChatSourceController
{
    /// <param name="connect">Makes a connection (tests pass a fake).</param>
    /// <param name="backoff">Wait before reconnect attempt N.</param>
    public YouTubeChatController(SettingsStore settings, Func<string, IChatConnection>? connect = null,
        Func<int, TimeSpan>? backoff = null)
        : base(settings, "youtube", connect ?? (input => new YouTubeChatClient(input)), backoff)
    {
    }

    // Links and video ids are case-sensitive: store them as typed.
    protected override string Normalize(string channel) => channel.Trim();

    protected override string Describe(string channel) => YouTubeTarget.Parse(channel)?.Label ?? channel;
}
