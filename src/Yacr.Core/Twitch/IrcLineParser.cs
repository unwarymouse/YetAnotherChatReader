using Yacr.Core.Chat;

namespace Yacr.Core.Twitch;

public abstract record IrcEvent;

/// <summary>Server keepalive; answer with <c>PONG </c> + payload.</summary>
public sealed record IrcPing(string Payload) : IrcEvent;

/// <summary>A chat line. <see cref="EmotesTag"/> is the raw IRCv3
/// <c>emotes</c> tag value ("" when absent); <see cref="Id"/> is the
/// message's id ("" when unknown), which moderation events refer to.</summary>
public sealed record IrcChatMessage(string Nick, string Text, bool IsAction, string EmotesTag, string Id = "")
    : IrcEvent;

public static class IrcLineParser
{
    private const string ActionPrefix = "\u0001ACTION ";

    public static IrcEvent? Parse(string line)
    {
        if (string.IsNullOrEmpty(line)) return null;

        // IRCv3 tags: a space-terminated "@k=v;k=v" prefix.
        string emotes = "", id = "", targetMsgId = "";
        if (line.StartsWith('@'))
        {
            int space = line.IndexOf(' ');
            string tagText = space < 0 ? line[1..] : line[1..space];
            line = space < 0 ? "" : line[(space + 1)..];
            foreach (var kv in tagText.Split(';'))
            {
                int eq = kv.IndexOf('=');
                if (eq < 0) continue;
                string value = kv[(eq + 1)..];
                switch (kv[..eq])
                {
                    case "emotes": emotes = value; break;
                    case "id": id = value; break;
                    case "target-msg-id": targetMsgId = value; break;
                }
            }
        }

        if (line.StartsWith("PING", StringComparison.Ordinal))
            return new IrcPing(line.Length > 5 ? line[5..] : "");

        // "[:prefix ]COMMAND params": read the command word itself, so a
        // chat message that merely contains "CLEARCHAT" is not mistaken for one.
        string prefix = "";
        string rest = line;
        if (rest.StartsWith(':'))
        {
            int prefixEnd = rest.IndexOf(' ');
            if (prefixEnd < 0) return null;
            prefix = rest[..prefixEnd];
            rest = rest[(prefixEnd + 1)..];
        }
        int commandEnd = rest.IndexOf(' ');
        string command = commandEnd < 0 ? rest : rest[..commandEnd];
        rest = commandEnd < 0 ? "" : rest[(commandEnd + 1)..];

        switch (command)
        {
            // ":tmi.twitch.tv CLEARMSG #channel :text" (tag target-msg-id).
            case "CLEARMSG":
                return targetMsgId.Length > 0 ? new ChatModeration(ChatModerationKind.DeleteMessage, targetMsgId) : null;
            // ":tmi.twitch.tv CLEARCHAT #channel[ :nick]".
            case "CLEARCHAT":
            {
                int colon = rest.IndexOf(" :", StringComparison.Ordinal);
                string target = colon < 0 ? "" : rest[(colon + 2)..].Trim();
                return target.Length > 0
                    ? new ChatModeration(ChatModerationKind.ClearUser, target)
                    : new ChatModeration(ChatModerationKind.ClearAll);
            }
            case "PRIVMSG":
                break;
            default:
                return null;
        }

        // ":nick!user@host PRIVMSG #channel :message text"
        int bang = prefix.IndexOf('!');
        string nick = (bang < 0 ? prefix : prefix[..bang]).TrimStart(':');
        int textStart = rest.IndexOf(" :", StringComparison.Ordinal);
        if (textStart < 0) return null;
        string text = rest[(textStart + 2)..];

        bool isAction = false;
        // An action missing its closing \u0001 is still an action.
        if (text.StartsWith(ActionPrefix, StringComparison.Ordinal))
        {
            text = text[ActionPrefix.Length..];
            isAction = true;
        }
        // No control character goes on to the speech path.
        text = text.Replace("\u0001", "");
        return new IrcChatMessage(nick, text, isAction, emotes, id);
    }
}
