using Xunit;
using Yacr.Audio.Chat;
using Yacr.Audio.Playback;
using Yacr.Core;
using Yacr.Core.Chat;
using Yacr.Core.Settings;
using Yacr.Core.Twitch;
using Yacr.Core.Voices;

namespace Yacr.Tests;

/// <summary>Regression tests for bugs found in the ninth review sweep
/// (playback, chat speaking and music).</summary>
public class NinthSweepPlaybackTests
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

    private sealed class ChatRig : IDisposable
    {
        public readonly SettingsStore Settings = new(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
        public readonly FakeEngine Engine = new("fake", "[Fake]");
        public readonly GatedOutput Output = new();
        public readonly List<string> Synthesized = new();
        public readonly TwitchChatController Twitch;
        public readonly SpeakWorker Worker;
        public readonly ChatCoordinator Chat;

        public ChatRig()
        {
            Engine.VoicesToReturn.Add(new VoiceInfo("fake", "v1", "[Fake] Voice 1"));
            Engine.OnSynth = (text, _, _) =>
            {
                lock (Synthesized) Synthesized.Add(text);
                return new AudioClip(new[] { 0.5f }, 22050);
            };
            var voices = new VoiceController(Settings, new ITtsEngine[] { Engine }, "voices");
            voices.Refresh();
            var filter = new ChatFilterPipeline(Settings);
            Twitch = new TwitchChatController(Settings);
            Worker = new SpeakWorker(voices.EngineFor, Output);
            Worker.Start();
            var speaker = new ChatSpeaker(voices, filter, Worker, Settings);
            Chat = new ChatCoordinator(Settings, filter, Twitch, speaker, Worker);
        }

        public void Say(string nick, string text, string id) =>
            Chat.HandleMessage(new IrcChatMessage(nick, text, false, "", id));

        public string LastSynthesized()
        {
            Assert.True(TestDirs.WaitFor(() => Worker.IsIdle));
            lock (Synthesized) return Synthesized[^1];
        }

        public void Dispose()
        {
            Worker.Dispose();
            Twitch.Dispose();
        }
    }

    // ---- Sticky speaker: a cancelled message must not leave the next one nameless ----

    [Fact]
    public void After_the_sticky_speakers_message_is_deleted_unread_their_next_message_names_them()
    {
        using var rig = new ChatRig();
        rig.Output.Gate.Reset();                           // bob's message holds playback
        rig.Say("bob", "first", "b1");
        Assert.True(TestDirs.WaitFor(() => Volatile.Read(ref rig.Output.Plays) == 1));
        rig.Say("alice", "hello", "a1");                   // queued as "alice says hello"

        rig.Chat.HandleModeration(new ChatModeration(ChatModerationKind.DeleteMessage, "a1"));
        rig.Output.Gate.Set();
        Assert.True(TestDirs.WaitFor(() => rig.Worker.IsIdle));
        Assert.Equal(1, Volatile.Read(ref rig.Output.Plays));   // alice's "hello" was never heard

        rig.Say("alice", "sorry", "a2");

        Assert.Equal("alice says sorry", rig.LastSynthesized());
    }

    [Fact]
    public void After_chat_speech_is_switched_off_and_on_the_next_message_names_its_chatter()
    {
        using var rig = new ChatRig();
        rig.Output.Gate.Reset();                           // bob's message holds playback
        rig.Say("bob", "first", "b1");
        Assert.True(TestDirs.WaitFor(() => Volatile.Read(ref rig.Output.Plays) == 1));
        rig.Say("alice", "hello", "a1");                   // queued, then cut by the switch

        rig.Chat.SetChatSpeakEnabled(false);
        Assert.True(TestDirs.WaitFor(() => rig.Worker.IsIdle));
        rig.Chat.SetChatSpeakEnabled(true);
        rig.Say("alice", "still there?", "a2");

        Assert.Equal("alice says still there?", rig.LastSynthesized());
    }

    // ---- Full queue: cancelled items must not push out live ones ----

    [Fact]
    public void A_full_queue_drops_a_cancelled_item_before_one_that_is_still_wanted()
    {
        var engine = new FakeEngine("fake", "[Fake]");
        var spoken = new List<string>();
        engine.OnSynth = (text, _, _) =>
        {
            lock (spoken) spoken.Add(text);
            return new AudioClip(new[] { 0.5f }, 22050);
        };
        var output = new GatedOutput();
        using var worker = new SpeakWorker(_ => engine, output)
        {
            ReadAudioFile = _ => new AudioClip(new[] { 0.5f }, 22050),
        };
        int dropped = 0;
        worker.Dropped += n => Interlocked.Add(ref dropped, n);
        var voice = new VoiceInfo("fake", "v1", "[Fake] v1");
        worker.Start();

        output.Gate.Reset();
        worker.EnqueueAudio("playing.wav", 1.0);            // holds playback (a soundbite: no prefetch)
        Assert.True(TestDirs.WaitFor(() => Volatile.Read(ref output.Plays) == 1));
        worker.Enqueue("keep", voice, 100, 1.0);
        var spam = Enumerable.Range(0, SpeakWorker.MaxQueueSize - 1)
            .Select(_ => worker.Enqueue("spam", voice, 100, 1.0)).ToList();
        worker.CancelItems(spam);                          // e.g. a moderator timed the spammer out

        worker.Enqueue("new", voice, 100, 1.0);           // the queue is full
        output.Gate.Set();
        Assert.True(TestDirs.WaitFor(() => worker.IsIdle));

        lock (spoken) Assert.Equal(new[] { "keep", "new" }, spoken);
        Assert.Equal(0, Volatile.Read(ref dropped));
    }

    // ---- Follow-up: queue overflow, music controls, NaN at low volume ----

    [Fact]
    public void After_the_sticky_speakers_message_is_dropped_by_a_full_queue_their_next_message_names_them()
    {
        using var rig = new ChatRig();
        rig.Worker.ReadAudioFile = _ => new AudioClip(new[] { 0.5f }, 22050);
        rig.Output.Gate.Reset();                           // bob's message holds playback
        rig.Say("bob", "first", "b1");
        Assert.True(TestDirs.WaitFor(() => Volatile.Read(ref rig.Output.Plays) == 1));
        rig.Say("alice", "hello", "a1");                   // queued as "alice says hello"
        for (int i = 0; i < SpeakWorker.MaxQueueSize; i++)
            rig.Worker.EnqueueAudio("airhorn.wav", 1.0);  // e.g. soundbite commands: alice's item is dropped

        rig.Output.Gate.Set();
        Assert.True(TestDirs.WaitFor(() => rig.Worker.IsIdle));
        lock (rig.Synthesized) Assert.DoesNotContain("alice says hello", rig.Synthesized);

        rig.Say("alice", "sorry", "a2");

        Assert.Equal("alice says sorry", rig.LastSynthesized());
    }

    [Fact]
    public void A_message_dropped_because_only_music_controls_are_queued_does_not_make_its_chatter_sticky()
    {
        using var rig = new ChatRig();
        rig.Output.Gate.Reset();                           // bob's message holds playback
        rig.Say("bob", "first", "b1");
        Assert.True(TestDirs.WaitFor(() => Volatile.Read(ref rig.Output.Plays) == 1));
        for (int i = 0; i < SpeakWorker.MaxQueueSize; i++) rig.Worker.EnqueueMusicClear();
        rig.Say("alice", "hello", "a1");                   // does not fit: dropped

        rig.Output.Gate.Set();
        Assert.True(TestDirs.WaitFor(() => rig.Worker.IsIdle));
        rig.Say("alice", "again", "a2");

        Assert.Equal("alice says again", rig.LastSynthesized());
    }

    private sealed class RecordingMixer : IMusicMixer
    {
        public int Clears;
        public void SetMusic(AudioClip music, double gain) { }
        public void ClearMusic(bool force = false) => Interlocked.Increment(ref Clears);
        public void UpdateState(MusicStateChange change) { }
    }

    [Fact]
    public void A_full_queue_of_music_controls_drops_the_new_speech_instead_of_running_a_clear_early()
    {
        var engine = new FakeEngine("fake", "[Fake]");
        var output = new GatedOutput();
        var mixer = new RecordingMixer();
        using var worker = new SpeakWorker(_ => engine, output)
        {
            ReadAudioFile = _ => new AudioClip(new[] { 0.5f }, 22050),
            MusicMixer = mixer,
        };
        var droppedSeqs = new List<int>();
        worker.ItemDropped += seq => { lock (droppedSeqs) droppedSeqs.Add(seq); };
        var voice = new VoiceInfo("fake", "v1", "[Fake] v1");
        worker.Start();

        output.Gate.Reset();
        worker.EnqueueAudio("playing.wav", 1.0);            // speech with music under it, still playing
        Assert.True(TestDirs.WaitFor(() => Volatile.Read(ref output.Plays) == 1));
        for (int i = 0; i < SpeakWorker.MaxQueueSize; i++) worker.EnqueueMusicClear();

        int late = worker.Enqueue("late", voice, 100, 1.0);

        Assert.Equal(0, Volatile.Read(ref mixer.Clears));   // the music under the playing item is not cut
        lock (droppedSeqs) Assert.Equal(new[] { late }, droppedSeqs);
        output.Gate.Set();
        Assert.True(TestDirs.WaitFor(() => worker.IsIdle));
        Assert.Equal(SpeakWorker.MaxQueueSize, Volatile.Read(ref mixer.Clears));
        Assert.Equal(0, Volatile.Read(ref engine.SynthCalls));
    }

    [Theory]
    [InlineData(0.5f)]
    [InlineData(1.0f)]
    public void Scaling_at_or_below_full_volume_turns_a_nan_sample_into_silence(float gain)
    {
        var clip = new AudioClip(new[] { 0.5f, float.NaN, -0.5f }, 22050);

        var scaled = SpeakWorker.Scale(clip, gain);

        Assert.Equal(new[] { 0.5f * gain, 0f, -0.5f * gain }, scaled.Samples);
    }

    [Theory]
    [InlineData(0.5f)]
    [InlineData(1f)]
    [InlineData(0f)]
    public void Scaling_at_or_below_full_volume_clamps_an_infinite_sample_to_full_scale(float gain)
    {
        var clip = new AudioClip(new[] { float.PositiveInfinity, 0.25f, float.NegativeInfinity }, 22050);

        var scaled = SpeakWorker.Scale(clip, gain);

        Assert.Equal(new[] { 1f * gain, 0.25f * gain, -1f * gain }, scaled.Samples);
        Assert.All(scaled.Samples, s => Assert.True(float.IsFinite(s)));
    }
}
