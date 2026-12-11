using Xunit;
using Yacr.Audio.Edge;
using Yacr.Audio.Engines;
using Yacr.Audio.Music;
using Yacr.Audio.Playback;
using Yacr.Core;
using Yacr.Core.Settings;

namespace Yacr.Tests;

/// <summary>Regression tests for bugs found in the sixth review sweep
/// (Yacr.Audio).</summary>
public class SixthSweepAudioTests
{
    // ---- Music bed: effects are in place before the new clip is heard ------

    [Fact]
    public void Music_set_with_effects_is_shaped_from_its_first_rendered_block()
    {
        // The stream keeps running between tracks, so the audio thread
        // renders while SetMusic works. A constant (DC) clip is silenced by
        // the radio band-pass; any block that carries the DC level was the
        // plain music leaking out before the effect was ready.
        using var mixer = new MusicMixer { AutoStart = false };
        mixer.UpdateState(new MusicStateChange { Effects = new[] { "radio" } });
        var music = new float[MusicMixer.TargetSampleRate * 20];   // processed synchronously
        Array.Fill(music, 0.5f);

        float loudest = 0f;
        int blocksWithMusic = 0;
        using var done = new ManualResetEventSlim(false);
        var renderer = new Thread(() =>
        {
            var block = new float[MusicMixer.BlockSize * 2];
            while (!done.IsSet)
            {
                mixer.Render(block, MusicMixer.BlockSize);
                if (!mixer.HasMusic) continue;
                blocksWithMusic++;
                foreach (var v in block) loudest = Math.Max(loudest, Math.Abs(v));
            }
        }) { IsBackground = true };
        renderer.Start();

        mixer.SetMusic(new AudioClip(music, MusicMixer.TargetSampleRate), 1.0);
        // A few blocks after SetMusic returned, too (waited for, not slept
        // for: a busy run can keep the renderer off the CPU for 50 ms).
        var after = new float[MusicMixer.BlockSize * 2];
        int atReturn = Volatile.Read(ref blocksWithMusic);
        Assert.True(TestDirs.WaitFor(() => Volatile.Read(ref blocksWithMusic) >= atReturn + 3, 10_000));
        done.Set();
        renderer.Join();
        mixer.Render(after, MusicMixer.BlockSize);

        Assert.True(blocksWithMusic > 0);
        Assert.True(loudest < 0.05f, $"plain music was heard before the effect applied (peak {loudest})");
        Assert.True(after.Max(Math.Abs) < 0.05f);
    }

    private static object? Field(MusicMixer mixer, string name) =>
        typeof(MusicMixer).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(mixer);

    /// <summary>Render blocks until <paramref name="ready"/> holds (or 20 s
    /// pass), returning the loudest sample heard and whether it got ready.</summary>
    private static (float Loudest, bool Ready) RenderUntil(MusicMixer mixer, Func<bool> ready)
    {
        float loudest = 0f;
        var block = new float[MusicMixer.BlockSize * 2];
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            bool isReady = ready();
            mixer.Render(block, MusicMixer.BlockSize);
            foreach (var v in block) loudest = Math.Max(loudest, Math.Abs(v));
            if (isReady) return (loudest, true);
        }
        return (loudest, false);
    }

    [Fact]
    public void Long_music_set_with_effects_stays_silent_until_shaped()
    {
        // InlineTags.md: "the first sample heard is already shaped", for
        // clips of any length. A DC clip under the radio band-pass is silent;
        // plain music playing while the effect processes would carry 0.5.
        using var mixer = new MusicMixer { AutoStart = false };
        mixer.UpdateState(new MusicStateChange { Effects = new[] { "radio" } });
        var music = new float[MusicMixer.TargetSampleRate * 40];      // over the 20 s sync limit
        Array.Fill(music, 0.5f);

        mixer.SetMusic(new AudioClip(music, MusicMixer.TargetSampleRate), 1.0);
        var (loudest, ready) = RenderUntil(mixer, () => Field(mixer, "_effected") != null);

        Assert.True(ready, "the effects never finished");
        Assert.True(loudest < 0.05f, $"plain music was heard before the effect applied (peak {loudest})");
    }

    [Theory]
    [InlineData(2)]     // effects processed at once
    [InlineData(40)]    // effects processed in the background
    public void Changing_music_effects_while_playing_leaves_no_plain_gap(int seconds)
    {
        using var mixer = new MusicMixer { AutoStart = false };
        mixer.UpdateState(new MusicStateChange { Effects = new[] { "radio" } });
        var music = new float[MusicMixer.TargetSampleRate * seconds];
        Array.Fill(music, 0.5f);
        mixer.SetMusic(new AudioClip(music, MusicMixer.TargetSampleRate), 1.0);
        Assert.True(RenderUntil(mixer, () => Field(mixer, "_effected") != null).Ready);
        var radio = Field(mixer, "_effected");

        // The audio thread keeps rendering while the new effect is applied.
        float loudest = 0f;
        using var stop = new ManualResetEventSlim(false);
        var renderer = new Thread(() =>
        {
            var block = new float[MusicMixer.BlockSize * 2];
            while (!stop.IsSet)
            {
                mixer.Render(block, MusicMixer.BlockSize);
                foreach (var v in block) loudest = Math.Max(loudest, Math.Abs(v));
            }
        }) { IsBackground = true };
        renderer.Start();
        mixer.UpdateState(new MusicStateChange { Effects = new[] { "tinny" } });
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (ReferenceEquals(Field(mixer, "_effected"), radio) && DateTime.UtcNow < deadline) Thread.Sleep(5);
        Thread.Sleep(20);
        stop.Set();
        renderer.Join();

        Assert.False(ReferenceEquals(Field(mixer, "_effected"), radio), "the new effect never applied");
        Assert.True(loudest < 0.05f, $"plain music was heard while the effect changed (peak {loudest})");
    }

    [Fact]
    public void Music_set_after_a_deferred_clear_does_not_use_the_old_messages_effects()
    {
        using var mixer = new MusicMixer { AutoStart = false };
        var tone = TestAudio.Tone(MusicMixer.TargetSampleRate, MusicMixer.TargetSampleRate, 440, 0.5f);
        mixer.UpdateState(new MusicStateChange { Effects = new[] { "radio" } });
        mixer.SetMusic(new AudioClip(tone, MusicMixer.TargetSampleRate), 1.0);
        mixer.UpdateState(new MusicStateChange { StartFadeout = 5 });
        mixer.ClearMusic();                               // waits for the fade-out

        var dc = new float[MusicMixer.TargetSampleRate];
        Array.Fill(dc, 0.5f);
        mixer.SetMusic(new AudioClip(dc, MusicMixer.TargetSampleRate), 1.0);   // next message: no effects

        var block = new float[MusicMixer.BlockSize * 2];
        mixer.Render(block, MusicMixer.BlockSize);
        Assert.All(block, v => Assert.Equal(0.5f, v, 1e-4f));
    }

    [Fact]
    public void Music_output_that_stopped_on_its_own_is_reopened_by_the_next_music()
    {
        if (AudioDevices.List().Count < 2) return;   // no real output device on this machine
        using var mixer = new MusicMixer();
        var quiet = new AudioClip(new float[MusicMixer.TargetSampleRate], MusicMixer.TargetSampleRate);
        var playerField = typeof(MusicMixer).GetField("_player",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

        mixer.SetMusic(quiet, 0.0);
        var first = (NAudio.Wave.WasapiPlayer?)playerField.GetValue(mixer);
        Assert.NotNull(first);
        // What an unplugged or invalidated device does: the stream ends by itself.
        first.Stop();
        Assert.Equal(NAudio.Wave.PlaybackState.Stopped, first.PlaybackState);

        mixer.SetMusic(quiet, 0.0);
        var second = (NAudio.Wave.WasapiPlayer?)playerField.GetValue(mixer);

        Assert.NotNull(second);
        Assert.NotSame(first, second);
        Assert.Equal(NAudio.Wave.PlaybackState.Playing, second.PlaybackState);
    }

    // ---- Edge: a cache that cannot be written keeps the fetched list --------

    private sealed class ListTransport : IEdgeTransport
    {
        public Task<string> FetchVoiceListJsonAsync(CancellationToken ct) =>
            Task.FromResult(EdgeVoiceCatalogTests.SampleJson);

        public Task<byte[]> SynthesizeAsync(string serverVoiceName, string rate, string escapedText,
            CancellationToken ct) => Task.FromResult(new byte[] { 1 });

        public void Dispose() { }
    }

    [Fact]
    public async Task Edge_voices_are_listed_even_when_the_voice_cache_cannot_be_saved()
    {
        string dir = TestDirs.NewTempDir();
        var settings = new SettingsStore(Path.Combine(dir, "settings.json"));
        // The cache's folder does not exist, so writing it fails.
        string cacheFile = Path.Combine(dir, "missing", "edge_voices.json");
        int changes = 0;
        using var engine = new EdgeEngine(settings, cacheFile, new ListTransport(),
            _ => new AudioClip(new float[] { 0.1f }, 24000), "en-US");
        engine.VoiceListChanged += () => Interlocked.Increment(ref changes);

        Assert.Empty(engine.Discover());
        await engine.PendingFetch.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, changes);
        Assert.Equal(new[] { "en-US-AvaNeural", "en-US-GuyNeural" }, engine.Discover().Select(v => v.Id));
        Assert.False(File.Exists(cacheFile));
    }
}
