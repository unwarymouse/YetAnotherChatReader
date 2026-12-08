using Xunit;
using Yacr.Audio.Music;
using Yacr.Audio.Playback;
using Yacr.Core;
using Yacr.Core.Voices;

namespace Yacr.Tests;

/// <summary>Regression tests for bugs found in the seventh review sweep
/// (Yacr.Audio).</summary>
public class SeventhSweepAudioTests
{
    // ---- Music bed: nothing from one message leaks into the next ----------

    private static AudioClip Constant(float level, int seconds = 5)
    {
        var samples = new float[MusicMixer.TargetSampleRate * seconds];
        Array.Fill(samples, level);
        return new AudioClip(samples, MusicMixer.TargetSampleRate);
    }

    [Fact]
    public void A_fade_in_set_up_by_the_last_message_does_not_fade_in_the_next_messages_music()
    {
        // Message A: music, a fade-out, and *mfadein* for a next music that
        // never comes. Its end-of-message clear waits on the fade-out.
        using var mixer = new MusicMixer { AutoStart = false };
        mixer.SetMusic(Constant(0.5f), 1.0);
        mixer.UpdateState(new MusicStateChange { StartFadeout = 2.0 });
        mixer.UpdateState(new MusicStateChange { PendingFadein = 2.0 });
        mixer.ClearMusic();

        // Message B starts plain music while A is still fading out.
        mixer.SetMusic(Constant(0.5f), 1.0);
        var block = new float[MusicMixer.BlockSize * 2];
        mixer.Render(block, MusicMixer.BlockSize);

        Assert.Equal(0.5f, block[0], 3);
        Assert.Equal(0.5f, block[^1], 3);
    }

    // ---- Speak worker: Stop means nothing more is played -----------------

    private sealed class StopRaceOutput : IAudioOutput
    {
        public readonly ManualResetEventSlim PlayReached = new(false);
        public readonly ManualResetEventSlim StopCalled = new(false);
        public int Played;

        public void Play(AudioClip clip, Action? onStarted = null) => Interlocked.Increment(ref Played);

        public void Play(AudioClip clip, Action? onStarted, Func<bool> cancelled)
        {
            // The worker has decided to play; Stop() arrives before the
            // output checks whether it still should.
            PlayReached.Set();
            StopCalled.Wait(5000);
            if (!cancelled()) Play(clip, onStarted);
        }

        public void Stop() => StopCalled.Set();
    }

    [Fact]
    public void A_clip_that_reaches_the_output_after_Stop_is_not_played()
    {
        var engine = new FakeEngine("fake", "[Fake]");
        var output = new StopRaceOutput();
        var worker = new SpeakWorker(_ => engine, output);
        worker.Start();
        worker.Enqueue("hello", new VoiceInfo("fake", "v1", "[Fake] v1"), 100, 1.0);
        Assert.True(output.PlayReached.Wait(5000));

        worker.Stop();

        Assert.Equal(0, output.Played);
    }
}
