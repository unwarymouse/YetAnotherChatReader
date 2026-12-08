using System.Diagnostics;
using Xunit;
using Yacr.Audio.Playback;
using Yacr.Core;
using Yacr.Core.Voices;

namespace Yacr.Tests;

public class SpeakWorkerItemTests
{
    private sealed class RecordingOutput : IAudioOutput
    {
        public readonly List<AudioClip> Played = new();
        public void Play(AudioClip clip, Action? onStarted = null)
        {
            lock (Played) Played.Add(clip);
            onStarted?.Invoke();
        }
        public void Stop() { }
        public AudioClip[] Snapshot() { lock (Played) return Played.ToArray(); }
    }

    private sealed class RecordingMixer : IMusicMixer
    {
        public readonly List<string> Calls = new();
        public void SetMusic(AudioClip music, double gain) => Calls.Add($"set {music.Frames} {gain}");
        public void ClearMusic(bool force = false) => Calls.Add($"clear {force}");
        public void UpdateState(MusicStateChange change) => Calls.Add($"state pan={change.Pan} fade={change.StartFadeout}");
    }

    private sealed class Rig : IDisposable
    {
        public readonly FakeEngine Engine = new("fake", "[Fake]");
        public readonly RecordingOutput Output = new();
        public readonly RecordingMixer Mixer = new();
        public readonly SpeakWorker Worker;
        public readonly List<string> Status = new();
        public readonly List<string> Failed = new();
        public readonly Dictionary<string, AudioClip> Files = new();
        private int _done;

        public Rig()
        {
            Engine.OnSynth = (text, _, _) => new AudioClip(Enumerable.Repeat(0.5f, 100).ToArray(), 1000);
            Worker = new SpeakWorker(kind => kind == "fake" ? Engine : null, Output)
            {
                MusicMixer = Mixer,
                ReadAudioFile = path => Files.TryGetValue(path, out var clip)
                    ? clip
                    : throw new FileNotFoundException("missing", path),
            };
            Worker.ItemDone += _ => Interlocked.Increment(ref _done);
            Worker.Status += (message, _) => { lock (Status) Status.Add(message); };
            Worker.Failed += message => { lock (Failed) Failed.Add(message); };
            Worker.Start();
        }

        public void WaitDone(int count) => Assert.True(TestDirs.WaitFor(() => _done >= count), $"done={_done}");
        public void Dispose() => Worker.Dispose();
    }

    private static readonly VoiceInfo Voice = new("fake", "v1", "[Fake] v1");

    private static AudioClip Constant(float value, int frames, int sr = 1000) =>
        new(Enumerable.Repeat(value, frames).ToArray(), sr);

    [Fact]
    public void Soundbite_is_played_at_its_volume()
    {
        using var rig = new Rig();
        rig.Files["a.ogg"] = Constant(0.8f, 50);

        rig.Worker.EnqueueAudio("a.ogg", 0.5);
        rig.WaitDone(1);

        var clip = Assert.Single(rig.Output.Snapshot());
        Assert.Equal(1000, clip.SampleRate);
        Assert.All(clip.Samples, v => Assert.Equal(0.4f, v, 5));
    }

    [Fact]
    public void Soundbite_speed_changes_the_playback_rate()
    {
        using var rig = new Rig();
        rig.Files["a.ogg"] = Constant(0.5f, 50);

        rig.Worker.EnqueueAudio("a.ogg", 1.0, speed: 70);
        rig.Worker.EnqueueAudio("a.ogg", 1.0, speed: 999);      // clamped to 200
        rig.WaitDone(2);

        var played = rig.Output.Snapshot();
        Assert.Equal(700, played[0].SampleRate);
        Assert.Equal(2000, played[1].SampleRate);
    }

    [Fact]
    public void Soundbite_effects_and_pan_are_applied()
    {
        using var rig = new Rig();
        rig.Files["a.ogg"] = Constant(0.5f, 40);

        rig.Worker.EnqueueAudio("a.ogg", 1.0, 100, new[] { "pitch_high" }, pan: -1.0);
        rig.WaitDone(1);

        var clip = Assert.Single(rig.Output.Snapshot());
        Assert.Equal(1300, clip.SampleRate);               // pitch trick
        Assert.Equal(2, clip.Channels);                    // panned to stereo
        Assert.Equal(0.5f, clip.Samples[0], 4);            // left
        Assert.Equal(0f, clip.Samples[1], 4);              // right
    }

    [Fact]
    public void Unreadable_soundbite_is_skipped_with_a_status_message()
    {
        using var rig = new Rig();
        rig.Files["ok.ogg"] = Constant(0.5f, 10);

        rig.Worker.EnqueueAudio("gone.ogg", 1.0);
        rig.Worker.EnqueueAudio("ok.ogg", 1.0);
        rig.WaitDone(2);

        Assert.Equal("Soundbite skipped (FileNotFoundException): gone.ogg", Assert.Single(rig.Status));
        Assert.Single(rig.Output.Snapshot());
    }

    [Fact]
    public void Delay_blocks_the_queue_for_its_duration()
    {
        using var rig = new Rig();
        var clock = Stopwatch.StartNew();

        rig.Worker.EnqueueDelay(0.3);
        rig.WaitDone(1);

        Assert.InRange(clock.Elapsed.TotalSeconds, 0.25, 3.0);
        Assert.Empty(rig.Output.Snapshot());
    }

    [Fact]
    public void Cancelling_a_delay_ends_it_early()
    {
        using var rig = new Rig();
        var clock = Stopwatch.StartNew();

        int seq = rig.Worker.EnqueueDelay(30);
        Assert.True(TestDirs.WaitFor(() => !rig.Worker.IsIdle));
        Thread.Sleep(100);
        rig.Worker.CancelItem(seq);
        rig.WaitDone(1);

        Assert.True(clock.Elapsed.TotalSeconds < 5);
    }

    [Fact]
    public void Tts_effects_and_pan_are_applied_after_synthesis()
    {
        using var rig = new Rig();

        rig.Worker.Enqueue("hi", Voice, 100, 0.5, new[] { "pitch_low" }, pan: 1.0);
        rig.WaitDone(1);

        var clip = Assert.Single(rig.Output.Snapshot());
        Assert.Equal(700, clip.SampleRate);
        Assert.Equal(2, clip.Channels);
        Assert.Equal(0f, clip.Samples[0], 4);
        Assert.Equal(0.25f, clip.Samples[1], 4);           // 0.5 synth * 0.5 volume, right only
    }

    [Fact]
    public void Mix_places_each_sound_at_its_offset()
    {
        using var rig = new Rig();
        rig.Files["a.ogg"] = Constant(0.25f, 100);         // 0.1 s at 1 kHz
        rig.Files["b.ogg"] = Constant(0.5f, 100);

        rig.Worker.EnqueueAudioMix(new[] { "a.ogg", "b.ogg" }, new[] { 0.0, 0.05 }, 1.0, 100, null, 0.0, null);
        rig.WaitDone(1);

        var clip = Assert.Single(rig.Output.Snapshot());
        Assert.Equal(1, clip.Channels);
        Assert.Equal(150, clip.Frames);
        Assert.Equal(0.25f, clip.Samples[10], 5);          // a alone
        Assert.Equal(0.75f, clip.Samples[75], 5);          // overlap
        Assert.Equal(0.5f, clip.Samples[140], 5);          // b alone
    }

    [Fact]
    public void Mix_resamples_to_the_first_source_and_applies_speed_and_volume()
    {
        using var rig = new Rig();
        rig.Files["a.ogg"] = Constant(0.5f, 100, sr: 1000);
        rig.Files["b.ogg"] = Constant(0.5f, 200, sr: 2000);    // same 0.1 s at another rate

        rig.Worker.EnqueueAudioMix(new[] { "a.ogg", "b.ogg" }, new[] { 0.0, 0.1 }, 0.5, 50, null, 0.0, null);
        rig.WaitDone(1);

        var clip = Assert.Single(rig.Output.Snapshot());
        Assert.Equal(1000, clip.SampleRate);
        // Speed 50 doubles each sound to 0.2 s; b starts at 0.1 s.
        Assert.Equal(300, clip.Frames);
        Assert.Equal(0.25f, clip.Samples[50], 5);
        Assert.Equal(0.5f, clip.Samples[150], 5);
        Assert.Equal(0.25f, clip.Samples[250], 5);
    }

    [Fact]
    public void Mix_with_trailing_speech_synthesizes_and_overlays_it()
    {
        using var rig = new Rig();
        rig.Files["gun.ogg"] = Constant(0.25f, 100);
        var trailing = new TrailingTts("freeze", Voice, 100, 0.5, null, 0.0, 0.2);

        rig.Worker.EnqueueAudioMix(new[] { "gun.ogg" }, new[] { 0.0 }, 1.0, 100, null, 0.0, trailing);
        rig.WaitDone(1);

        var clip = Assert.Single(rig.Output.Snapshot());
        Assert.Equal(300, clip.Frames);                    // 0.2 s offset + 0.1 s of speech
        Assert.Equal(0.25f, clip.Samples[50], 5);
        Assert.Equal(0f, clip.Samples[150], 5);
        Assert.Equal(0.25f, clip.Samples[250], 5);         // 0.5 synth * 0.5 volume
        Assert.Contains(rig.Status, s => s.StartsWith("Mix-TTS: synth 6-char line in '[Fake] v1' @ 0.20s"));
    }

    [Fact]
    public void Mix_becomes_stereo_when_any_source_is_stereo()
    {
        using var rig = new Rig();
        rig.Files["mono.ogg"] = Constant(0.25f, 50);
        rig.Files["stereo.ogg"] = new AudioClip(Enumerable.Repeat(0.5f, 100).ToArray(), 1000, 2);

        rig.Worker.EnqueueAudioMix(new[] { "mono.ogg", "stereo.ogg" }, new[] { 0.0, 0.0 }, 1.0, 100, null, 0.0, null);
        rig.WaitDone(1);

        var clip = Assert.Single(rig.Output.Snapshot());
        Assert.Equal(2, clip.Channels);
        Assert.Equal(50, clip.Frames);
        Assert.Equal(0.75f, clip.Samples[0], 5);
        Assert.Equal(0.75f, clip.Samples[1], 5);
    }

    [Fact]
    public void Mix_with_nothing_playable_finishes_quietly()
    {
        using var rig = new Rig();

        rig.Worker.EnqueueAudioMix(new[] { "gone.ogg" }, new[] { 0.0 }, 1.0, 100, null, 0.0, null);
        rig.WaitDone(1);

        Assert.Empty(rig.Output.Snapshot());
        Assert.Single(rig.Status);
    }

    [Fact]
    public void Music_items_reach_the_mixer_in_queue_order()
    {
        using var rig = new Rig();

        rig.Worker.EnqueueMusicSet(Constant(0.1f, 240), 0.3);
        rig.Worker.Enqueue("hello", Voice, 100, 1.0);
        rig.Worker.EnqueueMusicState(new MusicStateChange { Pan = -0.5, StartFadeout = 2 });
        rig.Worker.EnqueueMusicClear();
        rig.WaitDone(4);

        Assert.Equal(new[] { "set 240 0.3", "state pan=-0.5 fade=2", "clear False" }, rig.Mixer.Calls);
        Assert.Single(rig.Output.Snapshot());
    }

    [Fact]
    public void Sequence_numbers_are_shared_across_item_kinds()
    {
        using var rig = new Rig();
        rig.Files["a.ogg"] = Constant(0.5f, 10);

        Assert.Equal(0, rig.Worker.NextSeq);
        Assert.Equal(0, rig.Worker.EnqueueDelay(0.01));
        Assert.Equal(1, rig.Worker.EnqueueAudio("a.ogg", 1.0));
        Assert.Equal(2, rig.Worker.EnqueueMusicClear());
        Assert.Equal(3, rig.Worker.NextSeq);
        rig.WaitDone(3);
    }

    [Fact]
    public void CancelAll_also_cancels_an_item_that_is_being_prefetched()
    {
        var engine = new FakeEngine("fake", "[Fake]");
        var release = new ManualResetEventSlim(false);
        engine.OnSynth = (text, _, _) =>
        {
            if (text == "two") release.Wait(10_000);     // hold the prefetch mid-synthesis
            return new AudioClip(new[] { 0.5f }, 1000);
        };
        var played = new List<AudioClip>();
        var gate = new ManualResetEventSlim(false);
        var output = new CallbackOutput(
            (clip, onStarted) =>
            {
                lock (played) played.Add(clip);
                onStarted?.Invoke();                      // prefetches "two" and blocks in its synth
                gate.Wait(10_000);
            },
            () => gate.Set());
        using var worker = new SpeakWorker(kind => engine, output);
        int done = 0;
        worker.ItemDone += _ => Interlocked.Increment(ref done);
        worker.Start();

        worker.Enqueue("one", Voice, 100, 1.0);
        worker.Enqueue("two", Voice, 100, 1.0);
        Assert.True(TestDirs.WaitFor(() => engine.SynthCalls == 2));   // "two" is mid-prefetch

        worker.CancelAll();
        release.Set();

        Assert.True(TestDirs.WaitFor(() => done == 2));
        Assert.True(TestDirs.WaitFor(() => worker.IsIdle));
        lock (played) Assert.Single(played);                          // "two" never played
    }

    private sealed class CallbackOutput(Action<AudioClip, Action?> play, Action stop) : IAudioOutput
    {
        public void Play(AudioClip clip, Action? onStarted = null) => play(clip, onStarted);
        public void Stop() => stop();
    }
}
