using System.Text;
using System.Text.Json;
using Yacr.Core.Chat;

namespace Yacr.Core.YouTube;

/// <summary>One chat message. <see cref="Author"/> has no leading "@"
/// and no spaces. Custom emoji appear in <see cref="Text"/> as their
/// ":name:" shortcut, and <see cref="EmotesTag"/> marks where they are,
/// in the same form as a Twitch <c>emotes</c> tag, so the native-emote
/// filter removes them from speech.</summary>
public sealed record YouTubeChatMessage(string Id, string Author, string Text, string EmotesTag,
    string ChannelId = "");

/// <summary>A moderator removed one message (<see cref="ByAuthor"/>
/// false, <see cref="Target"/> = message id) or every message of one
/// author (true, <see cref="Target"/> = their channel id).</summary>
public sealed record YouTubeRemoval(bool ByAuthor, string Target);

/// <summary>One reply from the live chat endpoint.
/// <see cref="Continuation"/> is null when the chat is over.
/// <see cref="AllMessagesContinuation"/> is set when the reply came from
/// the filtered "Top chat" view and names the unfiltered one.</summary>
public sealed record YouTubeChatBatch(IReadOnlyList<YouTubeChatMessage> Messages, string? Continuation,
    int TimeoutMs, string? AllMessagesContinuation, IReadOnlyList<YouTubeRemoval>? Removals = null)
{
    public static readonly YouTubeChatBatch Ended = new(Array.Empty<YouTubeChatMessage>(), null, 0, null);
}

public static class YouTubeChatParser
{
    // Ordinary messages, Super Chats and member messages. Stickers,
    // membership notices and YouTube's own notices carry nothing to read.
    private static readonly string[] MessageRenderers =
    {
        "liveChatTextMessageRenderer", "liveChatPaidMessageRenderer", "liveChatMembershipItemRenderer",
    };

    public static YouTubeChatBatch Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!TryGet(doc.RootElement, out var chat, "continuationContents", "liveChatContinuation")
            || chat.ValueKind != JsonValueKind.Object)
            return YouTubeChatBatch.Ended;

        var (continuation, timeoutMs) = ReadContinuation(chat);
        var messages = new List<YouTubeChatMessage>();
        var removals = new List<YouTubeRemoval>();
        if (chat.TryGetProperty("actions", out var actions) && actions.ValueKind == JsonValueKind.Array)
        {
            foreach (var action in actions.EnumerateArray())
            {
                if (TryGet(action, out var item, "addChatItemAction", "item") && ReadMessage(item) is { } message)
                    messages.Add(message);
                else if (ReadRemoval(action) is { } removal)
                    removals.Add(removal);
            }
        }
        return new YouTubeChatBatch(messages, continuation, timeoutMs, ReadAllMessagesContinuation(chat), removals);
    }

    /// <summary>Follow <paramref name="path"/> through nested objects.</summary>
    private static bool TryGet(JsonElement element, out JsonElement found, params string[] path)
    {
        found = element;
        foreach (var name in path)
        {
            if (found.ValueKind != JsonValueKind.Object || !found.TryGetProperty(name, out var next)) return false;
            found = next;
        }
        return true;
    }

    private static string Str(JsonElement owner, string name) =>
        owner.ValueKind == JsonValueKind.Object && owner.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? JsonText.GetString(value)
            : "";

    /// <summary>The token for the next request, from
    /// <c>continuations[0].&lt;any kind&gt;.continuation</c>.</summary>
    internal static (string? Continuation, int TimeoutMs) ReadContinuation(JsonElement owner)
    {
        if (!owner.TryGetProperty("continuations", out var list) || list.ValueKind != JsonValueKind.Array
            || list.GetArrayLength() == 0 || list[0].ValueKind != JsonValueKind.Object)
            return (null, 0);

        foreach (var kind in list[0].EnumerateObject())
        {
            string token = Str(kind.Value, "continuation");
            if (token.Length == 0) continue;
            int timeout = kind.Value.TryGetProperty("timeoutMs", out var t) && t.ValueKind == JsonValueKind.Number
                          && t.TryGetInt32(out int ms)
                ? ms
                : 0;
            return (token, timeout);
        }
        return (null, 0);
    }

    /// <summary>The chat header offers two views: "Top chat" (index 0,
    /// filtered) and "Live chat" (index 1, everything). Returns the
    /// second one's token unless it is already the selected view.</summary>
    private static string? ReadAllMessagesContinuation(JsonElement chat)
    {
        if (!TryGet(chat, out var items, "header", "liveChatHeaderRenderer", "viewSelector",
                "sortFilterSubMenuRenderer", "subMenuItems")
            || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() < 2)
            return null;

        var all = items[1];
        if (all.ValueKind != JsonValueKind.Object) return null;
        if (all.TryGetProperty("selected", out var selected) && selected.ValueKind == JsonValueKind.True) return null;
        return TryGet(all, out var token, "continuation", "reloadContinuationData", "continuation")
               && token.ValueKind == JsonValueKind.String
            ? JsonText.GetString(token)
            : null;
    }

    /// <summary>A moderator's deletion: YouTube either removes the message
    /// or marks it deleted, for one message or for all of one author's.</summary>
    private static YouTubeRemoval? ReadRemoval(JsonElement action)
    {
        if (action.ValueKind != JsonValueKind.Object) return null;
        foreach (var name in new[] { "removeChatItemAction", "markChatItemAsDeletedAction" })
        {
            if (action.TryGetProperty(name, out var a) && Str(a, "targetItemId") is { Length: > 0 } id)
                return new YouTubeRemoval(false, id);
        }
        foreach (var name in new[] { "removeChatItemByAuthorAction", "markChatItemsByAuthorAsDeletedAction" })
        {
            if (action.TryGetProperty(name, out var a) && Str(a, "externalChannelId") is { Length: > 0 } channel)
                return new YouTubeRemoval(true, channel);
        }
        return null;
    }

    private static YouTubeChatMessage? ReadMessage(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        foreach (var name in MessageRenderers)
        {
            if (!item.TryGetProperty(name, out var renderer) || renderer.ValueKind != JsonValueKind.Object) continue;

            string id = Str(renderer, "id");
            string author = TryGet(renderer, out var authorName, "authorName") ? CleanAuthor(Str(authorName, "simpleText")) : "";
            if (id.Length == 0 || author.Length == 0) return null;
            if (!TryGet(renderer, out var runs, "message", "runs") || runs.ValueKind != JsonValueKind.Array) return null;

            var (text, tag) = ReadRuns(runs);
            return string.IsNullOrWhiteSpace(text)
                ? null
                : new YouTubeChatMessage(id, author, text, tag, Str(renderer, "authorExternalChannelId"));
        }
        return null;
    }

    /// <summary>"@Some Name" becomes "Some_Name": one token, like a Twitch
    /// nick, so the chat log, commands and voice lists can all use it.</summary>
    public static string CleanAuthor(string name) =>
        string.Join("_", name.Trim().TrimStart('@').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static (string Text, string EmotesTag) ReadRuns(JsonElement runs)
    {
        var text = new StringBuilder();
        var ranges = new List<string>();
        int position = 0;                 // in code points, as the emote filter counts
        bool afterEmoji = false;

        void Append(string s)
        {
            text.Append(s);
            foreach (var _ in s.EnumerateRunes()) position++;
        }

        foreach (var run in runs.EnumerateArray())
        {
            if (run.ValueKind != JsonValueKind.Object) continue;

            if (run.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String)
            {
                string s = JsonText.GetString(t);
                if (s.Length == 0) continue;
                if (afterEmoji && !char.IsWhiteSpace(s[0])) Append(" ");
                Append(s);
                afterEmoji = false;
                continue;
            }

            if (!run.TryGetProperty("emoji", out var emoji) || emoji.ValueKind != JsonValueKind.Object) continue;
            bool custom = emoji.TryGetProperty("isCustomEmoji", out var c) && c.ValueKind == JsonValueKind.True;
            if (!custom)
            {
                // A standard emoji: its id is the emoji itself.
                Append(Str(emoji, "emojiId"));
                continue;
            }

            string shortcut = emoji.TryGetProperty("shortcuts", out var shortcuts)
                              && shortcuts.ValueKind == JsonValueKind.Array && shortcuts.GetArrayLength() > 0
                              && shortcuts[0].ValueKind == JsonValueKind.String
                ? JsonText.GetString(shortcuts[0])
                : "";
            if (shortcut.Length == 0) continue;

            // Keep the picture's name apart from the words around it.
            if (text.Length > 0 && !char.IsWhiteSpace(text[^1])) Append(" ");
            int start = position;
            Append(shortcut);
            ranges.Add($"{start}-{position - 1}");
            afterEmoji = true;
        }
        return (text.ToString(), ranges.Count == 0 ? "" : "yt:" + string.Join(",", ranges));
    }
}
