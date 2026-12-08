using Xunit;
using Yacr.Audio.Chat;
using Yacr.Audio.Playback;
using Yacr.Core;
using Yacr.Core.Chat;
using Yacr.Core.Settings;
using Yacr.Core.Voices;

namespace Yacr.Tests;

public class ChatSpeakerTests
{
    private sealed class InstantOutput : IAudioOutput
    {
        public int Plays;
        public void Play(AudioClip clip, Action? onStarted = null)
        {
            Interlocked.Increment(ref Plays);
            onStarted?.Invoke();
        }
        public void Stop() { }
    }

    private sealed class Rig : IDisposable
    {
        public readonly SettingsStore Settings = new(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
        public readonly FakeEngine Engine = new("fake", "[Fake]");
        public readonly List<(string Text, string VoiceId, int Speed)> Spoken = new();
        public readonly List<float> Peaks = new();
        public readonly List<string> Status = new();
        public readonly InstantOutput Output = new();
        public readonly VoiceController Voices;
        public readonly ChatFilterPipeline Filter;
        public readonly SpeakWorker Worker;
        public readonly ChatSpeaker Speaker;
        private int _done;

        public Rig(int voiceCount = 2)
        {
            for (int i = 1; i <= voiceCount; i++)
                Engine.VoicesToReturn.Add(new VoiceInfo("fake", $"v{i}", $"[Fake] Voice {i}"));
            Engine.OnSynth = (text, voice, speed) =>
            {
                lock (Spoken) Spoken.Add((text, voice.FullId, speed));
                return new AudioClip(new[] { 1.0f }, 22050);
            };
            Voices = new VoiceController(Settings, new ITtsEngine[] { Engine }, "voices");
            Voices.Refresh();
            Filter = new ChatFilterPipeline(Settings);
            Worker = new SpeakWorker(Voices.EngineFor, new PeakOutput(this));
            Worker.ItemDone += _ => Interlocked.Increment(ref _done);
            Worker.Start();
            Speaker = new ChatSpeaker(Voices, Filter, Worker, Settings)
            {
                ShowStatus = (message, _) => { lock (Status) Status.Add(message); },
            };
        }

        private sealed class PeakOutput(Rig rig) : IAudioOutput
        {
            public void Play(AudioClip clip, Action? onStarted = null)
            {
                lock (rig.Peaks) rig.Peaks.Add(clip.Samples.Max(Math.Abs));
                onStarted?.Invoke();
            }
            public void Stop() { }
        }

        public void WaitDone(int count) => Assert.True(TestDirs.WaitFor(() => _done >= count));

        public void Dispose() => Worker.Dispose();
    }

    [Fact]
    public void Chatter_with_a_custom_voice_gets_that_voice_speed_and_volume()
    {
        using var rig = new Rig();
        rig.Speaker.CurrentMainVoice = () => rig.Voices.Voices[0];
        rig.Filter.CustomVoices["alice"] = new CustomVoice("fake:v2", 150, 50);

        Assert.True(rig.Speaker.EnqueueChatSpeech("alice says hi", "Alice"));
        rig.WaitDone(1);

        Assert.Equal(("alice says hi", "fake:v2", 150), Assert.Single(rig.Spoken));
        Assert.Equal(0.5f, Assert.Single(rig.Peaks), 3);
    }

    [Fact]
    public void Other_chatters_use_the_main_voice_and_the_chat_sliders()
    {
        using var rig = new Rig();
        rig.Speaker.CurrentMainVoice = () => rig.Voices.Voices[0];
        rig.Speaker.DefaultSpeed = () => 120;
        rig.Speaker.DefaultVolume = () => 0.25f;

        rig.Speaker.EnqueueChatSpeech("bob says hello", "bob");
        rig.WaitDone(1);

        Assert.Equal(("bob says hello", "fake:v1", 120), Assert.Single(rig.Spoken));
        Assert.Equal(0.25f, Assert.Single(rig.Peaks), 3);
    }

    [Fact]
    public void Missing_custom_voice_falls_back_with_a_status_notice()
    {
        using var rig = new Rig();
        rig.Speaker.CurrentMainVoice = () => rig.Voices.Voices[0];
        rig.Filter.CustomVoices["alice"] = new CustomVoice("fake:gone", 150, 50);

        var (voice, speed, volume) = rig.Speaker.ResolveVoiceForNick("alice");

        Assert.Equal("fake:v1", voice!.FullId);
        Assert.Equal(100, speed);
        Assert.Equal(1f, volume);
        Assert.Equal("Custom voice 'fake:gone' for alice not found; using default.", Assert.Single(rig.Status));
    }

    [Fact]
    public void Without_a_selected_main_voice_the_saved_voice_then_the_first_voice_is_used()
    {
        using var rig = new Rig();
        Assert.Equal("fake:v1", rig.Speaker.ResolveVoiceForNick("x").Voice!.FullId);

        rig.Settings.SetStr("voice_name", "fake:v2");
        Assert.Equal("fake:v2", rig.Speaker.ResolveVoiceForNick("x").Voice!.FullId);
    }

    [Fact]
    public void With_no_voices_nothing_is_enqueued_and_the_user_is_told()
    {
        using var rig = new Rig(voiceCount: 0);

        Assert.False(rig.Speaker.EnqueueChatSpeech("hello", "bob"));
        Assert.Equal("Chat speak: no voice available -- pick one on the TTS tab.", Assert.Single(rig.Status));
    }

    [Fact]
    public void Inline_tags_are_stripped_from_spoken_text()
    {
        using var rig = new Rig();
        rig.Speaker.CurrentMainVoice = () => rig.Voices.Voices[0];

        Assert.True(rig.Speaker.EnqueueChatSpeech("bob says *voice:x* hello *fart*", "bob"));
        Assert.False(rig.Speaker.EnqueueChatSpeech(" *fart* ", "bob"));     // nothing left to say
        rig.WaitDone(1);

        Assert.Equal("bob says  hello", Assert.Single(rig.Spoken).Text);
    }

    [Fact]
    public void Preview_speaks_the_sample_line()
    {
        using var rig = new Rig();

        rig.Speaker.PreviewVoice(rig.Voices.Voices[1], 80, 0.5f);
        rig.WaitDone(1);

        Assert.Equal(("Hello, this is a voice preview.", "fake:v2", 80), Assert.Single(rig.Spoken));
        Assert.Equal("Previewing [Fake] Voice 2...", Assert.Single(rig.Status));
    }
}
