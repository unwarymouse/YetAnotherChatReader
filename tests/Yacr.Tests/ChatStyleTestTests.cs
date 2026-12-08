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

public class ChatStyleTestTests
{
    private sealed class Rig : IDisposable
    {
        public readonly SettingsStore Settings = new(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
        public readonly List<(string Text, string Voice, int Speed)> Spoken = new();
        public readonly VoiceController Voices;
        public readonly SoundbitesController Soundbites;
        public readonly SpeakWorker Worker;
        public readonly TwitchChatController Twitch;
        public readonly ChatCoordinator Chat;

        public Rig(bool soundbites)
        {
            Settings.SetBool("chat_soundbites_enabled", soundbites);
            Settings.SetInt("chat_soundbite_cooldown", 600);
            var engine = new FakeEngine("fake", "[Fake]");
            engine.VoicesToReturn.Add(new VoiceInfo("fake", "main", "[Fake] main"));
            engine.VoicesToReturn.Add(new VoiceInfo("fake", "bob", "[Fake] bob"));
            engine.OnSynth = (text, voice, speed) =>
            {
                lock (Spoken) Spoken.Add((text, voice.Id, speed));
                return new AudioClip(new[] { 0.1f }, 22050);
            };
            Voices = new VoiceController(Settings, new ITtsEngine[] { engine }, "voices");
            Voices.Refresh();
            var filter = new ChatFilterPipeline(Settings);
            Twitch = new TwitchChatController(Settings);
            Worker = new SpeakWorker(Voices.EngineFor, new SilentOutput());
            Worker.Start();
            Soundbites = new SoundbitesController(Settings, TestDirs.NewTempDir());
            var speaker = new ChatSpeaker(Voices, filter, Worker, Settings, Soundbites, new PresetsController(Settings));
            Chat = new ChatCoordinator(Settings, filter, Twitch, speaker, Worker);
        }

        private sealed class SilentOutput : IAudioOutput
        {
            public void Play(AudioClip clip, Action? onStarted = null) => onStarted?.Invoke();
            public void Stop() { }
        }

        public (string Text, string Voice, int Speed)[] SpokenNow()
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
    public void Each_line_is_filtered_and_spoken_as_its_own_message_in_the_test_voice()
    {
        using var rig = new Rig(soundbites: true);
        var main = rig.Voices.Voices[0];

        var result = rig.Chat.EnqueueChatStyleTest(
            "first line\n\n  *voice:bob* second *slow* line  \nthis is shit", main, 120, 0.5);

        Assert.Equal(3, result.LineCount);
        Assert.Empty(result.Notices);
        Assert.Equal(new[] { ("first line", "main", 120), ("second", "bob", 120), ("line", "bob", 70), ("this is", "main", 120) },
            rig.SpokenNow());
        // One seq per queued item, including the end-of-message music clears.
        Assert.Equal(Enumerable.Range(0, result.Seqs.Count), result.Seqs);
        Assert.True(result.Seqs.Count >= 4);
    }

    [Fact]
    public void Lines_that_fail_a_pre_filter_are_skipped_with_a_notice()
    {
        using var rig = new Rig(soundbites: false);
        var main = rig.Voices.Voices[0];
        string longLine = string.Join(" ", Enumerable.Repeat("word", 40));

        var result = rig.Chat.EnqueueChatStyleTest(
            $"see http://x.example/y\n{longLine}\nmeow meow meow meow\nfine", main, 100, 1.0);

        Assert.Equal(new[]
        {
            "Test line 1 skipped: URL filter matched.",
            "Test line 2 skipped: over word count (35).",
            "Test line 3 skipped: repetitive word filter.",
        }, result.Notices);
        Assert.Equal("fine", Assert.Single(rig.SpokenNow()).Text);
    }

    [Fact]
    public void Nothing_playable_gives_no_seqs()
    {
        using var rig = new Rig(soundbites: false);

        var result = rig.Chat.EnqueueChatStyleTest("\n  \nhttp://a.b/c", rig.Voices.Voices[0], 100, 1.0);

        Assert.Empty(result.Seqs);
        Assert.Equal(1, result.LineCount);
    }

    [Fact]
    public void A_cooldown_does_not_carry_from_one_test_line_to_the_next()
    {
        using var rig = new Rig(soundbites: true);
        var main = rig.Voices.Voices[0];

        rig.Chat.EnqueueChatStyleTest("*pause:0.1* one\n*slow* two", main, 100, 1.0);

        // Without the per-line cooldown reset, line 2's tag would be suppressed.
        Assert.Contains(("two", "main", 70), rig.SpokenNow());
        Assert.False(rig.Soundbites.IsOnCooldown("someone_else").Blocked);
    }
}
