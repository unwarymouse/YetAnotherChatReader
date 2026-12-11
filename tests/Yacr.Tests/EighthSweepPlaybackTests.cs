using Xunit;
using Yacr.Audio.Playback;
using Yacr.Core;

namespace Yacr.Tests;

/// <summary>Regression tests for bugs found in the eighth review sweep
/// (playback and music).</summary>
public class EighthSweepPlaybackTests
{
    // ---- Volume above 100%: a NaN sample must not fail the whole item ------

    [Fact]
    public void Soft_limiter_turns_a_nan_sample_into_silence_instead_of_throwing()
    {
        var clip = new AudioClip(new[] { 0.5f, float.NaN, -0.95f }, 22050);

        var scaled = SpeakWorker.Scale(clip, 2f);

        Assert.Equal(0f, scaled.Samples[1]);
        Assert.InRange(scaled.Samples[0], 0.8f, 1f);
        Assert.InRange(scaled.Samples[2], -1f, -0.8f);
    }

    private sealed class RecordingOutput : IAudioOutput
    {
        public int Played;
        public void Play(AudioClip clip, Action? onStarted = null)
        {
            Interlocked.Increment(ref Played);
            onStarted?.Invoke();
        }

        public void Stop() { }
    }

    [Fact]
    public void A_soundbite_with_a_nan_sample_still_plays_at_a_boosted_volume()
    {
        var output = new RecordingOutput();
        using var worker = new SpeakWorker(_ => null, output)
        {
            ReadAudioFile = _ => new AudioClip(new[] { 0.25f, float.NaN, -0.25f, 0.9f }, 22050),
        };
        var failures = new List<string>();
        int done = 0;
        worker.Failed += msg => { lock (failures) failures.Add(msg); };
        worker.ItemDone += _ => Interlocked.Increment(ref done);
        worker.Start();

        worker.EnqueueAudio("damaged.wav", volume: 1.5);

        Assert.True(TestDirs.WaitFor(() => Volatile.Read(ref done) == 1));
        Assert.Equal(1, Volatile.Read(ref output.Played));
        lock (failures) Assert.Empty(failures);
    }
}
