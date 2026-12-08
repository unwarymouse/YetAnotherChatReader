using Xunit;
using Yacr.Audio.Chat;
using Yacr.Audio.Playback;
using Yacr.Core;
using Yacr.Core.Chat;
using Yacr.Core.Settings;
using Yacr.Core.Twitch;
using Yacr.Core.Voices;

namespace Yacr.Tests;

public class ChatCoordinatorTests
{
    private sealed class GatedOutput : IAudioOutput
    {
        public readonly ManualResetEventSlim Gate = new(true);
        public int Plays;
        public void Play(AudioClip clip, Action? onStarted = null)
        {
            Interlocked.Increment(ref Plays);
            onStarted?.Invoke();
            Gate.Wait(10_000);
        }
        public void Stop() => Gate.Set();
    }

    private sealed class Rig : IDisposable
    {
        public readonly SettingsStore Settings = new(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
        public readonly FakeEngine Engine = new("fake", "[Fake]");
        public readonly GatedOutput Output = new();
        public readonly List<string> Spoken = new();
        public readonly List<string> Log = new();
        public readonly ChatFilterPipeline Filter;
        public readonly TwitchChatController Twitch;
        public readonly SpeakWorker Worker;
        public readonly ChatCoordinator Chat;
        public readonly VoiceController Voices;
        public readonly ChatSpeaker Speaker;

        public Rig()
        {
            Engine.VoicesToReturn.Add(new VoiceInfo("fake", "v1", "[Fake] Voice 1"));
            Engine.OnSynth = (text, _, _) =>
            {
                lock (Spoken) Spoken.Add(text);
                return new AudioClip(new[] { 0.5f }, 22050);
            };
            var voices = Voices = new VoiceController(Settings, new ITtsEngine[] { Engine }, "voices");
            voices.Refresh();
            Filter = new ChatFilterPipeline(Settings);
            Twitch = new TwitchChatController(Settings);
            Worker = new SpeakWorker(voices.EngineFor, Output);
            Worker.Start();
            var speaker = Speaker = new ChatSpeaker(voices, Filter, Worker, Settings);
            Chat = new ChatCoordinator(Settings, Filter, Twitch, speaker, Worker);
            Chat.LogLine += line => Log.Add(line);
            Chat.Clock = () => Now;
        }

        public DateTime Now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public void Say(string nick, string text, bool isAction = false) =>
            Chat.HandleMessage(new IrcChatMessage(nick, text, isAction, ""));

        public void Say(string nick, string text, string id, string source = "") =>
            Chat.HandleMessage(new IrcChatMessage(nick, text, false, "", id), source);

        public string[] SpokenNow()
        {
            Assert.True(TestDirs.WaitFor(() => Worker.IsIdle));
            lock (Spoken) return Spoken.ToArray();
        }

        public void Dispose()
        {
            Worker.Dispose();
            Twitch.Dispose();
        }
    }

    [Fact]
    public void Messages_are_logged_and_spoken_with_a_sticky_speaker()
    {
        using var rig = new Rig();

        rig.Say("alice", "hi everyone");
        rig.Say("alice", "how are you");
        rig.Say("bob", "waves", isAction: true);

        Assert.Equal(new[] { "alice says hi everyone", "how are you", "bob waves" }, rig.SpokenNow());
        Assert.Equal(3, rig.Log.Count);
        Assert.Matches(@"^\[\d\d:\d\d:\d\d\] alice: hi everyone$", rig.Log[0]);
        Assert.Matches(@"^\[\d\d:\d\d:\d\d\] \* bob waves$", rig.Log[2]);
        Assert.Equal("bob", rig.Twitch.LastSpokenNick);

        rig.Chat.ResetStickySpeaker(Yacr.Core.Chat.ChatLog.YouTubeTag);   // another source dropped
        Assert.Equal("bob", rig.Twitch.LastSpokenNick);
        rig.Chat.ResetStickySpeaker("");
        Assert.Null(rig.Twitch.LastSpokenNick);
    }

    [Fact]
    public void The_same_name_on_another_platform_does_not_continue_the_sticky_speaker()
    {
        using var rig = new Rig();

        rig.Say("bob", "hi from twitch");
        rig.Chat.HandleMessage(new IrcChatMessage("bob", "hi from youtube", false, ""), ChatLog.YouTubeTag);
        rig.Chat.HandleMessage(new IrcChatMessage("bob", "still me", false, ""), ChatLog.YouTubeTag);

        Assert.Equal(new[] { "bob says hi from twitch", "bob says hi from youtube", "still me" }, rig.SpokenNow());
    }

    [Fact]
    public void YouTube_chatters_are_kept_apart_from_twitch_names_by_default()
    {
        using var rig = new Rig();
        Assert.False(rig.Chat.ShareNamesAcrossPlatforms);
        rig.Filter.Mute("bob", null);

        rig.Say("bob", "muted on twitch");
        rig.Chat.HandleMessage(new IrcChatMessage("bob", "hello", false, ""), ChatLog.YouTubeTag);

        Assert.Equal(new[] { "bob says hello" }, rig.SpokenNow());     // said without the @
        Assert.Matches(@"^\[\d\d:\d\d:\d\d\] \[YT\] @bob: hello$", rig.Log[1]);
        Assert.Equal("@bob", ChatLog.ParseNickFromLine(rig.Log[1]));
    }

    [Fact]
    public void Sharing_names_makes_a_matching_youtube_handle_the_twitch_chatter()
    {
        using var rig = new Rig();
        rig.Chat.SetShareNamesAcrossPlatforms(true);
        rig.Filter.Mute("bob", null);

        rig.Chat.HandleMessage(new IrcChatMessage("bob", "hello", false, ""), ChatLog.YouTubeTag);

        Assert.Empty(rig.SpokenNow());
        Assert.Matches(@"^\[\d\d:\d\d:\d\d\] \[YT\] bob: hello$", rig.Log[0]);
        Assert.True(rig.Settings.GetBool(ChatCoordinator.ShareNamesKey, false));
    }

    [Fact]
    public void Filtered_messages_are_logged_but_not_spoken_and_do_not_move_the_sticky_speaker()
    {
        using var rig = new Rig();

        rig.Say("alice", "hello");
        rig.Say("bob", "look http://spam.example/x");
        rig.Say("alice", "again");

        Assert.Equal(new[] { "alice says hello", "again" }, rig.SpokenNow());
        Assert.Equal(3, rig.Log.Count);
    }

    [Fact]
    public void Disabling_chat_tts_stops_speaking_and_persists()
    {
        using var rig = new Rig();
        Assert.True(rig.Chat.ChatSpeakEnabled);            // default on

        rig.Chat.SetChatSpeakEnabled(false);
        rig.Say("alice", "hello");

        Assert.Empty(rig.SpokenNow());
        Assert.Single(rig.Log);                            // still logged
        Assert.False(rig.Settings.GetBool("twitch_speak", true));
    }

    [Fact]
    public void Disabling_chat_tts_drops_queued_speech()
    {
        using var rig = new Rig();
        rig.Output.Gate.Reset();                           // first message blocks in playback
        rig.Say("alice", "one");
        rig.Say("bob", "two");
        rig.Say("carol", "three");

        rig.Chat.SetChatSpeakEnabled(false);               // cancels current + queued

        Assert.True(TestDirs.WaitFor(() => rig.Worker.IsIdle));
    }

    [Fact]
    public void Fetched_emotes_reach_the_filter_and_the_status_text()
    {
        using var rig = new Rig();
        var seen = new List<string>();
        rig.Chat.EmoteStatusChanged += seen.Add;
        Assert.Equal("Not loaded yet.", rig.Chat.EmoteStatus);

        rig.Chat.OnEmotesFetched(new EmoteFetchResult(
            new HashSet<string> { "LULW" }, new HashSet<string>(), new HashSet<string> { "EZ", "Clap" },
            "BTTV HttpRequestException"));

        Assert.Equal("Loaded: FFZ 1, BTTV 0, 7TV 2  (errors: BTTV HttpRequestException)", rig.Chat.EmoteStatus);
        Assert.Equal(rig.Chat.EmoteStatus, Assert.Single(seen));
        Assert.Contains("LULW", rig.Filter.FfzEmotes);

        rig.Say("alice", "LULW nice");
        Assert.Equal(new[] { "alice says nice" }, rig.SpokenNow());
    }

    [Fact]
    public void With_a_delay_messages_are_logged_at_once_and_read_later()
    {
        using var rig = new Rig();
        rig.Chat.SetSpeechDelaySeconds(5);

        rig.Say("alice", "hello", "a1");
        rig.Chat.ReleaseDue();
        Assert.Empty(rig.SpokenNow());
        Assert.Single(rig.Log);

        rig.Now += TimeSpan.FromSeconds(5);
        rig.Chat.ReleaseDue();
        Assert.Equal(new[] { "alice says hello" }, rig.SpokenNow());
        Assert.Equal(5, rig.Settings.GetInt(ChatCoordinator.SpeechDelayKey, 0));
    }

    [Fact]
    public void A_message_deleted_during_the_delay_is_never_read()
    {
        using var rig = new Rig();
        rig.Chat.SetSpeechDelaySeconds(5);
        rig.Say("alice", "bad words", "a1");
        rig.Say("bob", "fine", "b1");

        rig.Chat.HandleModeration(new ChatModeration(ChatModerationKind.DeleteMessage, "a1"));
        rig.Now += TimeSpan.FromSeconds(5);
        rig.Chat.ReleaseDue();

        Assert.Equal(new[] { "bob says fine" }, rig.SpokenNow());
        Assert.Equal("--- a message was deleted by a moderator (not read) ---", rig.Log[^1]);
    }

    [Fact]
    public void A_banned_chatter_s_queued_messages_are_dropped()
    {
        using var rig = new Rig();
        rig.Output.Gate.Reset();                           // the first message holds playback
        rig.Say("alice", "one", "a1");
        Assert.True(TestDirs.WaitFor(() => Volatile.Read(ref rig.Output.Plays) == 1));
        rig.Say("bob", "spam", "b1");
        rig.Say("bob", "more spam", "b2");
        rig.Say("carol", "three", "c1");

        rig.Chat.HandleModeration(new ChatModeration(ChatModerationKind.ClearUser, "bob"));
        rig.Output.Gate.Set();

        Assert.True(TestDirs.WaitFor(() => rig.Worker.IsIdle));
        Assert.Equal(2, rig.Output.Plays);                // alice and carol
        Assert.Equal("--- bob's messages were removed by a moderator (2 messages not read) ---", rig.Log[^1]);
    }

    [Fact]
    public void Muting_a_chatter_stops_what_they_have_queued()
    {
        using var rig = new Rig();
        rig.Output.Gate.Reset();                           // the first message holds playback
        rig.Say("alice", "one", "a1");
        Assert.True(TestDirs.WaitFor(() => Volatile.Read(ref rig.Output.Plays) == 1));
        rig.Say("bob", "spam", "b1");
        rig.Say("bob", "more spam", "b2");
        rig.Say("carol", "three", "c1");

        rig.Filter.Mute("BOB", null);
        Assert.Equal(2, rig.Chat.StopChatter("BOB"));
        rig.Output.Gate.Set();

        Assert.True(TestDirs.WaitFor(() => rig.Worker.IsIdle));
        Assert.Equal(2, rig.Output.Plays);                // alice and carol
    }

    [Fact]
    public void With_the_switch_off_deletions_are_only_noted()
    {
        using var rig = new Rig();
        rig.Chat.SetSkipDeletedMessages(false);
        rig.Chat.SetSpeechDelaySeconds(5);
        rig.Say("alice", "hello", "a1");

        rig.Chat.HandleModeration(new ChatModeration(ChatModerationKind.ClearAll));
        rig.Now += TimeSpan.FromSeconds(5);
        rig.Chat.ReleaseDue();

        Assert.Equal(new[] { "alice says hello" }, rig.SpokenNow());
        Assert.Equal("--- the chat was cleared by a moderator ---", rig.Log[^1]);
        Assert.False(rig.Settings.GetBool(ChatCoordinator.SkipDeletedKey, true));
    }

    [Fact]
    public void Deletions_only_touch_their_own_platform_and_youtube_names_carry_the_at()
    {
        using var rig = new Rig();
        rig.Chat.SetSpeechDelaySeconds(5);
        rig.Say("bob", "from twitch", "t1");
        rig.Say("bob", "from youtube", "y1", ChatLog.YouTubeTag);

        rig.Chat.HandleModeration(new ChatModeration(ChatModerationKind.ClearUser, "bob"), ChatLog.YouTubeTag);
        rig.Now += TimeSpan.FromSeconds(5);
        rig.Chat.ReleaseDue();

        Assert.Equal(new[] { "bob says from twitch" }, rig.SpokenNow());
        Assert.Equal("--- [YT] @bob's messages were removed by a moderator (not read) ---", rig.Log[^1]);
    }

    [Fact]
    public void A_platform_can_be_kept_quiet()
    {
        using var rig = new Rig();
        rig.Chat.SetReadAloud(ChatLog.YouTubeTag, false);

        rig.Say("alice", "from youtube", "y1", ChatLog.YouTubeTag);
        rig.Say("bob", "from twitch", "t1");

        Assert.Equal(new[] { "bob says from twitch" }, rig.SpokenNow());
        Assert.Equal(2, rig.Log.Count);                    // still logged
        Assert.False(rig.Chat.IsReadAloud(ChatLog.YouTubeTag));
        Assert.True(rig.Chat.IsReadAloud(""));
        Assert.False(rig.Settings.GetBool("youtube_read_aloud", true));
    }

    [Fact]
    public void Turning_a_platform_off_stops_what_it_already_queued()
    {
        using var rig = new Rig();
        rig.Output.Gate.Reset();
        rig.Say("alice", "one", "t1");
        Assert.True(TestDirs.WaitFor(() => Volatile.Read(ref rig.Output.Plays) == 1));
        rig.Say("bob", "two", "y1", ChatLog.YouTubeTag);
        rig.Say("carol", "three", "t2");

        rig.Chat.SetReadAloud(ChatLog.YouTubeTag, false);
        rig.Output.Gate.Set();

        Assert.True(TestDirs.WaitFor(() => rig.Worker.IsIdle));
        Assert.Equal(2, rig.Output.Plays);
    }

    [Fact]
    public void A_muted_chatter_cannot_use_chat_commands()
    {
        using var rig = new Rig();
        rig.Settings.SetBool("chat_voice_command_enabled", true);
        rig.Filter.ReloadFromSettings();
        var commands = new ChatCommandHandler(rig.Filter, rig.Voices);
        var chat = new ChatCoordinator(rig.Settings, rig.Filter, rig.Twitch, rig.Speaker, rig.Worker, null, commands);
        rig.Filter.Mute("troll", null);

        chat.HandleMessage(new IrcChatMessage("troll", "!setvoice Voice 1", false, ""));
        chat.HandleMessage(new IrcChatMessage("friend", "!setvoice Voice 1", false, ""));

        Assert.False(rig.Filter.CustomVoices.ContainsKey("troll"));
        Assert.True(rig.Filter.CustomVoices.ContainsKey("friend"));
    }
}
