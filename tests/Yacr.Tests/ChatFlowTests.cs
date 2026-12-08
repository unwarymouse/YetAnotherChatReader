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

public class ChatFlowTests
{
    private sealed class Rig : IDisposable
    {
        public readonly SettingsStore Settings = new(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
        public readonly List<string> Spoken = new();
        public readonly List<string> PlayedFiles = new();
        public readonly List<string> Status = new();
        public readonly ChatFilterPipeline Filter;
        public readonly SoundbitesController Soundbites;
        public readonly IntroStingersController Stingers;
        public readonly TwitchChatController Twitch;
        public readonly SpeakWorker Worker;
        public readonly ChatCoordinator Chat;

        public Rig()
        {
            Settings.SetBool("chat_soundbites_enabled", true);
            Settings.SetBool("chat_voice_command_enabled", true);
            Settings.SetBool("chat_intro_stingers_enabled", true);
            var soundDir = TestDirs.NewTempDir();
            File.WriteAllText(Path.Combine(soundDir, "fanfare.ogg"), "x");
            Settings.SaveSoundbites(new[] { new SoundbiteEntry("fanfare", "fanfare.ogg") });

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
            Worker = new SpeakWorker(voices.EngineFor, new SilentOutput())
            {
                ReadAudioFile = path =>
                {
                    lock (PlayedFiles) PlayedFiles.Add(Path.GetFileName(path));
                    return new AudioClip(new[] { 0.1f }, 22050);
                },
            };
            Worker.Start();
            Soundbites = new SoundbitesController(Settings, soundDir);
            Stingers = new IntroStingersController(Settings);
            var speaker = new ChatSpeaker(voices, Filter, Worker, Settings, Soundbites, new PresetsController(Settings))
            {
                CurrentMainVoice = () => voices.Voices[0],
                ShowStatus = (message, _) => { lock (Status) Status.Add(message); },
            };
            var commands = new ChatCommandHandler(Filter, voices, Soundbites)
            {
                OnStatus = (message, _) => { lock (Status) Status.Add(message); },
                OnSoundbitePlay = speaker.EnqueueSoundbite,
            };
            Chat = new ChatCoordinator(Settings, Filter, Twitch, speaker, Worker, Stingers, commands);
        }

        private sealed class SilentOutput : IAudioOutput
        {
            public void Play(AudioClip clip, Action? onStarted = null) => onStarted?.Invoke();
            public void Stop() { }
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
    public void Tts_stinger_announces_once_and_shortens_the_first_message_prefix()
    {
        using var rig = new Rig();
        rig.Stingers.Add("alice", IntroStingersController.KindTts, "{Nick} has entered the chat");

        rig.Say("alice", "hello all");
        rig.Say("alice", "second message");
        rig.Say("bob", "hi");

        Assert.Equal(new[]
        {
            "main:Alice has entered the chat", "main:says hello all", "main:second message", "main:bob says hi",
        }, rig.SpokenNow());
        Assert.Contains("Intro stinger: alice -> TTS 'Alice has entered the chat'", rig.Status);
    }

    [Fact]
    public void Soundbite_stinger_plays_the_file_and_keeps_the_full_prefix()
    {
        using var rig = new Rig();
        rig.Stingers.Add("alice", IntroStingersController.KindSoundbite, "fanfare");

        rig.Say("alice", "hello");

        Assert.Equal(new[] { "main:alice says hello" }, rig.SpokenNow());
        Assert.Equal(new[] { "fanfare.ogg" }, rig.PlayedFiles);
        Assert.Contains("Intro stinger: alice -> soundbite 'fanfare' (fanfare.ogg)", rig.Status);
    }

    [Fact]
    public void Missing_soundbite_stinger_is_reported_and_still_counts_as_seen()
    {
        using var rig = new Rig();
        rig.Stingers.Add("alice", IntroStingersController.KindSoundbite, "nope");

        rig.Say("alice", "one");
        rig.Say("alice", "two");

        Assert.Single(rig.Status, s => s == "Intro stinger for alice: soundbite 'nope' missing -- skipped.");
        Assert.Empty(rig.PlayedFiles);
    }

    [Fact]
    public void Muted_chatters_do_not_get_a_stinger()
    {
        using var rig = new Rig();
        rig.Stingers.Add("alice", IntroStingersController.KindTts, "{nick} is here");
        rig.Filter.Mute("alice", null);

        rig.Say("alice", "hello");

        Assert.Empty(rig.SpokenNow());
        Assert.False(rig.Stingers.IsSeen("alice"));
    }

    [Fact]
    public void Stinger_templates_may_contain_inline_tags()
    {
        using var rig = new Rig();
        rig.Stingers.Add("alice", IntroStingersController.KindTts, "{nick} arrives *fanfare* in style");

        rig.Say("alice", "hi");

        Assert.Equal(new[] { "main:alice arrives", "main:in style", "main:says hi" }, rig.SpokenNow());
        Assert.Equal(new[] { "fanfare.ogg" }, rig.PlayedFiles);
    }

    [Fact]
    public void Commands_are_acted_on_and_never_spoken()
    {
        using var rig = new Rig();

        rig.Say("alice", "!setvoice bob 150");
        rig.Say("alice", "now in bob's voice");
        rig.Say("carol", "!fanfare");
        rig.Say("alice", "!resetvoice");
        rig.Say("alice", "back to main");

        Assert.Equal(new[] { "bob:alice says now in bob's voice", "main:back to main" }, rig.SpokenNow());
        Assert.Equal(new[] { "fanfare.ogg" }, rig.PlayedFiles);
        Assert.Contains("!setvoice: alice -> [Fake] bob (speed=150, vol=100)", rig.Status);
    }

    [Fact]
    public void Commands_and_stingers_still_work_while_chat_tts_is_off()
    {
        using var rig = new Rig();
        rig.Stingers.Add("alice", IntroStingersController.KindTts, "{nick} is here");
        rig.Chat.SetChatSpeakEnabled(false);

        rig.Say("alice", "!setvoice bob");
        rig.Say("alice", "not spoken");

        Assert.Equal(new[] { "main:alice is here" }, rig.SpokenNow());
        Assert.Equal("fake:bob", rig.Filter.CustomVoices["alice"].VoiceName);
    }
}
