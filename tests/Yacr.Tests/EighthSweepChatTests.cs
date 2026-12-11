using Xunit;
using Yacr.Audio.Chat;
using Yacr.Audio.Playback;
using Yacr.Core;
using Yacr.Core.Chat;
using Yacr.Core.InlineTags;
using Yacr.Core.Settings;
using Yacr.Core.Soundbites;
using Yacr.Core.Twitch;
using Yacr.Core.Voices;

namespace Yacr.Tests;

public class EighthSweepChatTests
{
    private sealed class SilentOutput : IAudioOutput
    {
        public void Play(AudioClip clip, Action? onStarted = null) => onStarted?.Invoke();
        public void Stop() { }
    }

    private sealed class Rig : IDisposable
    {
        public readonly SettingsStore Settings = new(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
        public readonly List<string> Spoken = new();
        public readonly List<string> Status = new();
        public readonly ChatFilterPipeline Filter;
        public readonly IntroStingersController Stingers;
        public readonly TwitchChatController Twitch;
        public readonly SpeakWorker Worker;
        public readonly ChatSpeaker Speaker;
        public readonly ChatCoordinator Chat;

        public Rig()
        {
            Settings.SetBool("chat_intro_stingers_enabled", true);
            Settings.SetBool("chat_voice_command_enabled", true);
            var engine = new FakeEngine("fake", "[Fake]");
            engine.VoicesToReturn.Add(new VoiceInfo("fake", "main", "[Fake] main"));
            engine.VoicesToReturn.Add(new VoiceInfo("fake", "bob", "[Fake] bob"));
            engine.OnSynth = (text, voice, _) =>
            {
                lock (Spoken) Spoken.Add($"{voice.Id}:{text}");
                return new AudioClip(new[] { 0.1f }, 22050);
            };
            var voices = new VoiceController(Settings, new ITtsEngine[] { engine }, "voices");
            voices.Refresh();
            Filter = new ChatFilterPipeline(Settings);
            Twitch = new TwitchChatController(Settings);
            Worker = new SpeakWorker(voices.EngineFor, new SilentOutput());
            Worker.Start();
            Stingers = new IntroStingersController(Settings);
            Speaker = new ChatSpeaker(voices, Filter, Worker, Settings,
                new SoundbitesController(Settings, TestDirs.NewTempDir()), new PresetsController(Settings))
            {
                // The Main Voice dropdown is empty (its filter matches
                // nothing): chat speech falls back to the first voice.
                CurrentMainVoice = () => null,
                ShowStatus = (message, _) => { lock (Status) Status.Add(message); },
            };
            var commands = new ChatCommandHandler(Filter, voices)
            {
                OnStatus = (message, _) => { lock (Status) Status.Add(message); },
            };
            Chat = new ChatCoordinator(Settings, Filter, Twitch, Speaker, Worker, Stingers, commands);
        }

        public void Say(string nick, string text) => Chat.HandleMessage(new IrcChatMessage(nick, text, false, ""));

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
    public void A_tts_stinger_that_was_skipped_does_not_drop_the_chatters_name()
    {
        using var rig = new Rig();
        rig.Stingers.Add("alice", IntroStingersController.KindTts, "{nick} has entered the chat");

        rig.Say("alice", "hello all");

        // The stinger could not be spoken, so the message must still say who it is.
        Assert.Equal(new[] { "main:alice says hello all" }, rig.SpokenNow());
        Assert.Contains("Intro stinger for alice: no default voice available -- skipped.", rig.Status);
        Assert.True(rig.Stingers.IsSeen("alice"));
    }

    [Fact]
    public void A_tts_stinger_that_queues_nothing_does_not_drop_the_chatters_name()
    {
        using var rig = new Rig();
        // Soundbites are off, so a tags-only template leaves nothing to say.
        rig.Stingers.Add("alice", IntroStingersController.KindTts, "*fanfare*");

        rig.Say("alice", "hi");

        Assert.Equal(new[] { "main:alice says hi" }, rig.SpokenNow());
    }

    [Fact]
    public void FireIntroStinger_reports_whether_it_queued_anything()
    {
        using var rig = new Rig();

        Assert.False(rig.Speaker.FireIntroStinger("alice", IntroStingersController.KindTts, "{nick} is here"));
        Assert.False(rig.Speaker.FireIntroStinger("alice", IntroStingersController.KindSoundbite, "missing"));
        Assert.False(rig.Speaker.FireIntroStinger("alice", "bogus", "x"));
    }

    [Theory]
    [InlineData("lessac 99999999999", "lessac", int.MaxValue, null)]
    [InlineData("lessac 150 -99999999999", "lessac", 150, int.MinValue)]
    [InlineData("lessac 99999999999.5", "lessac", int.MaxValue, null)]
    [InlineData("v 1.0e307", "v 1.0e307", null, null)]          // x100 is infinite: not a number
    public void SetVoice_numbers_too_big_for_an_int_are_still_numbers(string arg, string name, int? speed, int? volume)
    {
        Assert.Equal((name, speed, volume), ChatCommandHandler.ParseSetVoiceArgs(arg));
    }

    [Fact]
    public void SetVoice_with_a_huge_speed_is_clamped_instead_of_failing()
    {
        using var rig = new Rig();

        rig.Say("alice", "!setvoice bob 99999999999 99999999999");

        Assert.Equal(new CustomVoice("fake:bob", 200, 100), rig.Filter.CustomVoices["alice"]);
    }
}
