using Yacr.Core.Twitch;

namespace Yacr.Core.Chat;

public enum ChatModerationKind
{
    /// <summary>One message was deleted; <see cref="ChatModeration.Target"/> is its id.</summary>
    DeleteMessage,

    /// <summary>A chatter was timed out or banned, so all their messages
    /// go; <see cref="ChatModeration.Target"/> is their nick.</summary>
    ClearUser,

    /// <summary>The whole chat was cleared.</summary>
    ClearAll,
}

/// <summary>A moderator removed chat messages.</summary>
public sealed record ChatModeration(ChatModerationKind Kind, string Target = "") : IrcEvent;
