using System.Text.Json.Nodes;

namespace Yacr.Tests;

/// <summary>Small stand-ins for what YouTube sends, in the same shape.</summary>
internal static class YouTubeFixtures
{
    /// <summary>A watch page. <paramref name="continuation"/> null = no live chat.</summary>
    public static string Page(string? continuation, bool replay = false, string title = "My stream",
        bool withVersion = true)
    {
        string chat = continuation is null
            ? "{}"
            : "{\"liveChatRenderer\":{\"continuations\":[{\"reloadContinuationData\":{\"continuation\":\""
              + continuation + "\"}}]" + (replay ? ",\"isReplay\":true" : "") + ",\"header\":{\"x\":[1,2]}}}";
        return "<html><head><title>" + title + " - YouTube</title>"
               + "<link rel=\"canonical\" href=\"https://www.youtube.com/watch?v=abcdefghijk\">"
               + (withVersion ? "<script>ytcfg.set({\"INNERTUBE_CLIENT_VERSION\":\"2.20990101.00.00\"});</script>" : "")
               + "<script>var ytInitialData = {\"contents\":{\"conversationBar\":" + chat
               + "},\"after\":\"more page\"};</script></head><body>trailing } text</body></html>";
    }

    public static JsonObject Text(string id, string author, params JsonNode[] runs) => new()
    {
        ["addChatItemAction"] = new JsonObject
        {
            ["item"] = new JsonObject { ["liveChatTextMessageRenderer"] = Renderer(id, author, runs) },
        },
    };

    public static JsonObject Renderer(string id, string author, params JsonNode[] runs) => new()
    {
        ["id"] = id,
        ["authorName"] = new JsonObject { ["simpleText"] = author },
        ["message"] = new JsonObject { ["runs"] = new JsonArray(runs) },
    };

    public static JsonObject Run(string text) => new() { ["text"] = text };

    public static JsonObject CustomEmoji(string shortcut) => new()
    {
        ["emoji"] = new JsonObject
        {
            ["emojiId"] = "UCxxxxxxxxxxxxxxxxxxxxxx/abc",
            ["shortcuts"] = new JsonArray(shortcut),
            ["isCustomEmoji"] = true,
        },
    };

    public static JsonObject Emoji(string emoji) => new()
    {
        ["emoji"] = new JsonObject { ["emojiId"] = emoji },
    };

    /// <summary>A plain message: one text run.</summary>
    public static JsonObject Say(string id, string author, string text) => Text(id, author, Run(text));

    /// <summary>A chat reply. <paramref name="next"/> null = the chat is over.</summary>
    public static string Chat(string? next, string? allMessages = null, int timeoutMs = 10000,
        params JsonObject[] actions)
    {
        if (next is null) return "{\"responseContext\":{}}";
        var chat = new JsonObject
        {
            ["continuations"] = new JsonArray(new JsonObject
            {
                ["invalidationContinuationData"] = new JsonObject { ["timeoutMs"] = timeoutMs, ["continuation"] = next },
            }),
            ["actions"] = new JsonArray(actions.Cast<JsonNode>().ToArray()),
        };
        if (allMessages != null)
        {
            chat["header"] = new JsonObject
            {
                ["liveChatHeaderRenderer"] = new JsonObject
                {
                    ["viewSelector"] = new JsonObject
                    {
                        ["sortFilterSubMenuRenderer"] = new JsonObject
                        {
                            ["subMenuItems"] = new JsonArray(SubMenu("Top chat", true, "TOP"),
                                SubMenu("Live chat", false, allMessages)),
                        },
                    },
                },
            };
        }
        return new JsonObject
        {
            ["continuationContents"] = new JsonObject { ["liveChatContinuation"] = chat },
        }.ToJsonString();
    }

    public static JsonObject SubMenu(string title, bool selected, string token) => new()
    {
        ["title"] = title,
        ["selected"] = selected,
        ["continuation"] = new JsonObject
        {
            ["reloadContinuationData"] = new JsonObject { ["continuation"] = token },
        },
    };
}
