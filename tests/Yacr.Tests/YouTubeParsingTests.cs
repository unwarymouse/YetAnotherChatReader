using System.Text.Json.Nodes;
using Xunit;
using Yacr.Core.Chat;
using Yacr.Core.YouTube;
using static Yacr.Tests.YouTubeFixtures;

namespace Yacr.Tests;

public class YouTubeParsingTests
{
    [Theory]
    [InlineData("@LofiGirl", YouTubeTargetKind.Handle, "LofiGirl")]
    [InlineData("  LofiGirl ", YouTubeTargetKind.Handle, "LofiGirl")]
    [InlineData("some.name-1_x", YouTubeTargetKind.Handle, "some.name-1_x")]
    [InlineData("https://www.youtube.com/@LofiGirl", YouTubeTargetKind.Handle, "LofiGirl")]
    [InlineData("youtube.com/@LofiGirl/live", YouTubeTargetKind.Handle, "LofiGirl")]
    [InlineData("https://www.youtube.com/@LofiGirl/streams?view=2", YouTubeTargetKind.Handle, "LofiGirl")]
    [InlineData("https://www.youtube.com/@caf%C3%A9", YouTubeTargetKind.Handle, "café")]
    [InlineData("UCSJ4gkVC6NrvII8umztf0Ow", YouTubeTargetKind.Channel, "UCSJ4gkVC6NrvII8umztf0Ow")]
    [InlineData("https://www.youtube.com/channel/UCSJ4gkVC6NrvII8umztf0Ow/live", YouTubeTargetKind.Channel,
        "UCSJ4gkVC6NrvII8umztf0Ow")]
    [InlineData("https://www.youtube.com/watch?v=4t4AQ15yj1M", YouTubeTargetKind.Video, "4t4AQ15yj1M")]
    [InlineData("https://www.youtube.com/watch?app=desktop&v=4t4AQ15yj1M&t=10s", YouTubeTargetKind.Video, "4t4AQ15yj1M")]
    [InlineData("https://youtu.be/4t4AQ15yj1M?si=abc", YouTubeTargetKind.Video, "4t4AQ15yj1M")]
    [InlineData("https://www.youtube.com/live/4t4AQ15yj1M", YouTubeTargetKind.Video, "4t4AQ15yj1M")]
    [InlineData("https://www.youtube.com/live_chat?is_popout=1&v=4t4AQ15yj1M", YouTubeTargetKind.Video, "4t4AQ15yj1M")]
    public void Input_is_recognised(string input, YouTubeTargetKind kind, string id)
    {
        var target = YouTubeTarget.Parse(input);
        Assert.NotNull(target);
        Assert.Equal(kind, target.Kind);
        Assert.Equal(id, target.Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("two words")]
    [InlineData("@")]
    [InlineData("https://www.youtube.com/")]
    [InlineData("https://www.youtube.com/feed/subscriptions")]
    public void Other_input_is_rejected(string input) => Assert.Null(YouTubeTarget.Parse(input));

    [Fact]
    public void A_target_names_its_page_and_itself()
    {
        var handle = YouTubeTarget.Parse("@café")!;
        Assert.Equal("https://www.youtube.com/@caf%C3%A9/live", handle.Url);
        Assert.Equal("@café", handle.Label);
        Assert.True(handle.FollowsChannel);

        var channel = YouTubeTarget.Parse("UCSJ4gkVC6NrvII8umztf0Ow")!;
        Assert.Equal("https://www.youtube.com/channel/UCSJ4gkVC6NrvII8umztf0Ow/live", channel.Url);
        Assert.True(channel.FollowsChannel);

        var video = YouTubeTarget.Parse("https://youtu.be/4t4AQ15yj1M")!;
        Assert.Equal("https://www.youtube.com/watch?v=4t4AQ15yj1M", video.Url);
        Assert.Equal("video 4t4AQ15yj1M", video.Label);
        Assert.False(video.FollowsChannel);
    }

    [Fact]
    public void A_live_page_gives_the_chat_token()
    {
        var page = YouTubePage.Parse(Page("TOKEN%3D%3D", title: "Tom &amp; Jerry live"));
        Assert.Equal("TOKEN%3D%3D", page.Continuation);
        Assert.Equal("Tom & Jerry live", page.Title);
        Assert.Equal("abcdefghijk", page.VideoId);
        Assert.Equal("2.20990101.00.00", page.ClientVersion);
        Assert.True(page.HasPageData);
    }

    [Fact]
    public void A_page_without_live_chat_gives_no_token()
    {
        var offline = YouTubePage.Parse(Page(null));
        Assert.Null(offline.Continuation);
        Assert.True(offline.HasPageData);

        Assert.Null(YouTubePage.Parse(Page("TOKEN", replay: true)).Continuation);
    }

    [Fact]
    public void A_page_that_is_not_youtube_content_is_flagged()
    {
        var wall = YouTubePage.Parse("<html><title>Before you continue</title><form action=\"https://consent.youtube.com/save\"></form></html>");
        Assert.Null(wall.Continuation);
        Assert.False(wall.HasPageData);
        Assert.Null(wall.VideoId);
    }

    [Fact]
    public void A_missing_client_version_falls_back()
    {
        Assert.Equal(YouTubePage.FallbackClientVersion, YouTubePage.Parse(Page("T", withVersion: false)).ClientVersion);
    }

    [Fact]
    public void A_quoted_copy_of_the_marker_is_skipped()
    {
        string html = "<script>var x = \"{\\\"liveChatRenderer\\\":{}}\"; var y = {\"liveChatRenderer\": oops};</script>"
                      + Page("REAL");
        Assert.Equal("REAL", YouTubePage.Parse(html).Continuation);
    }

    [Fact]
    public void Messages_and_the_next_token_are_read()
    {
        var batch = YouTubeChatParser.Parse(Chat("NEXT", timeoutMs: 5000, actions: new[]
        {
            Say("id1", "@alice", "hello there"),
            Say("id2", "@Bob Smith", "hi"),
        }));

        Assert.Equal("NEXT", batch.Continuation);
        Assert.Equal(5000, batch.TimeoutMs);
        Assert.Null(batch.AllMessagesContinuation);
        Assert.Equal(new[]
        {
            new YouTubeChatMessage("id1", "alice", "hello there", ""),
            new YouTubeChatMessage("id2", "Bob_Smith", "hi", ""),
        }, batch.Messages);
    }

    [Fact]
    public void Custom_emoji_are_marked_so_the_emote_filter_removes_them()
    {
        var batch = YouTubeChatParser.Parse(Chat("N", actions: new[]
        {
            Text("id1", "@alice", Run("nice"), CustomEmoji(":cat-orange:"), CustomEmoji(":wave:"), Run("one "),
                Emoji("\U0001F600"), Run(" ok")),
        }));

        var message = Assert.Single(batch.Messages);
        Assert.Equal("nice :cat-orange: :wave: one \U0001F600 ok", message.Text);
        Assert.Equal("yt:5-16,18-23", message.EmotesTag);
        Assert.Equal("nice one \U0001F600 ok", Filters.StripNativeEmoteRanges(message.Text, message.EmotesTag));
    }

    [Fact]
    public void Emoji_positions_count_code_points()
    {
        var batch = YouTubeChatParser.Parse(Chat("N", actions: new[]
        {
            Text("id1", "@alice", Emoji("\U0001F600"), Run(" hi "), CustomEmoji(":x:")),
        }));

        var message = Assert.Single(batch.Messages);
        Assert.Equal("yt:5-7", message.EmotesTag);
        Assert.Equal("\U0001F600 hi", Filters.StripNativeEmoteRanges(message.Text, message.EmotesTag));
    }

    [Fact]
    public void Super_chats_and_member_messages_are_read_and_notices_are_not()
    {
        JsonObject Item(string renderer, JsonObject body) => new()
        {
            ["addChatItemAction"] = new JsonObject { ["item"] = new JsonObject { [renderer] = body } },
        };

        var paid = Renderer("p1", "@carol", Run("take my money"));
        paid["purchaseAmountText"] = new JsonObject { ["simpleText"] = "$5.00" };
        var notice = new JsonObject
        {
            ["id"] = "n1",
            ["message"] = new JsonObject { ["runs"] = new JsonArray(Run("Welcome to live chat!")) },
        };
        var joined = new JsonObject
        {
            ["id"] = "m2",
            ["authorName"] = new JsonObject { ["simpleText"] = "@erin" },
            ["headerSubtext"] = new JsonObject { ["runs"] = new JsonArray(Run("New member")) },
        };

        var batch = YouTubeChatParser.Parse(Chat("N", actions: new[]
        {
            Item("liveChatPaidMessageRenderer", paid),
            Item("liveChatMembershipItemRenderer", Renderer("m1", "@dave", Run("one year!"))),
            Item("liveChatMembershipItemRenderer", joined),
            Item("liveChatViewerEngagementMessageRenderer", notice),
            Item("liveChatPaidStickerRenderer", Renderer("s1", "@frank", Run("sticker"))),
            new JsonObject { ["removeChatItemAction"] = new JsonObject { ["targetItemId"] = "id0" } },
            Say("e1", "@gina", "   "),
            Say("", "@harry", "no id"),
            Say("e3", "", "no author"),
        }));

        Assert.Equal(new[] { "carol: take my money", "dave: one year!" },
            batch.Messages.Select(m => $"{m.Author}: {m.Text}"));
    }

    [Fact]
    public void The_unfiltered_view_is_offered_until_it_is_selected()
    {
        Assert.Equal("ALL", YouTubeChatParser.Parse(Chat("N", allMessages: "ALL")).AllMessagesContinuation);

        var selected = JsonNode.Parse(Chat("N", allMessages: "ALL"))!;
        var items = selected["continuationContents"]!["liveChatContinuation"]!["header"]!["liveChatHeaderRenderer"]!
            ["viewSelector"]!["sortFilterSubMenuRenderer"]!["subMenuItems"]!.AsArray();
        items[0]!["selected"] = false;
        items[1]!["selected"] = true;
        Assert.Null(YouTubeChatParser.Parse(selected.ToJsonString()).AllMessagesContinuation);
    }

    [Fact]
    public void A_reply_without_chat_means_the_stream_is_over()
    {
        var batch = YouTubeChatParser.Parse(Chat(null));
        Assert.Null(batch.Continuation);
        Assert.Empty(batch.Messages);
    }

    [Fact]
    public void Log_lines_can_carry_a_source_tag()
    {
        var time = new DateTime(2026, 1, 2, 9, 5, 7);
        Assert.Equal("[09:05:07] [YT] dave: yo", ChatLog.FormatLine(time, "dave", "yo", false, ChatLog.YouTubeTag));
        Assert.Equal("[09:05:07] [YT] * dave waves", ChatLog.FormatLine(time, "dave", "waves", true, ChatLog.YouTubeTag));
        Assert.Equal("dave", ChatLog.ParseNickFromLine("[09:05:07] [YT] dave: yo"));
        Assert.Equal("dave", ChatLog.ParseNickFromLine("[09:05:07] [YT] * dave waves"));
    }

    [Fact]
    public void Moderator_removals_and_author_channel_ids_are_read()
    {
        var say = Say("m1", "@alice", "hi");
        say["addChatItemAction"]!["item"]!["liveChatTextMessageRenderer"]!["authorExternalChannelId"] = "UCalice";
        var batch = YouTubeChatParser.Parse(Chat("NEXT", actions: new[]
        {
            say,
            new JsonObject { ["removeChatItemAction"] = new JsonObject { ["targetItemId"] = "m0" } },
            new JsonObject { ["markChatItemAsDeletedAction"] = new JsonObject { ["targetItemId"] = "m9" } },
            new JsonObject { ["removeChatItemByAuthorAction"] = new JsonObject { ["externalChannelId"] = "UCbob" } },
            new JsonObject { ["markChatItemsByAuthorAsDeletedAction"] = new JsonObject { ["externalChannelId"] = "UCeve" } },
        }));

        Assert.Equal("UCalice", Assert.Single(batch.Messages).ChannelId);
        Assert.Equal(new[]
        {
            new YouTubeRemoval(false, "m0"), new YouTubeRemoval(false, "m9"),
            new YouTubeRemoval(true, "UCbob"), new YouTubeRemoval(true, "UCeve"),
        }, batch.Removals);
    }
}
