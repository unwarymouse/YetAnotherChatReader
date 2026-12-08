using Xunit;
using Yacr.Audio.Music;
using Yacr.Core.Settings;

namespace Yacr.Tests;

public class MusicControllerTests
{
    private static (MusicController Music, SettingsStore Settings, string Dir) New()
    {
        var settings = new SettingsStore(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
        var dir = TestDirs.NewTempDir();
        return (new MusicController(settings, dir), settings, dir);
    }

    [Fact]
    public void Default_gain_is_thirty_percent_and_changes_persist()
    {
        var (music, settings, dir) = New();
        Assert.Equal(0.30, music.Gain, 6);

        music.SetGain(0.456);
        music.SetGain(7);                                  // clamped

        Assert.Equal(1.0, music.Gain, 6);
        Assert.Equal(1.0, new MusicController(settings, dir).Gain, 6);
    }

    [Fact]
    public void Entries_can_be_added_renamed_and_removed()
    {
        var (music, settings, dir) = New();

        Assert.True(music.Add(" Sneak ", "sneak.ogg"));
        Assert.False(music.Add("sneak", "other.ogg"));     // duplicate, case-insensitive
        Assert.False(music.Add("", "x.ogg"));
        Assert.True(music.Add("alert", "alert.ogg"));
        Assert.False(music.Update("sneak", "alert", "x.ogg"));   // target exists
        Assert.True(music.Update("SNEAK", "Stealth", "stealth.ogg"));
        Assert.False(music.Update("missing", "y", "y.ogg"));
        Assert.True(music.Remove("alert"));
        Assert.False(music.Remove("alert"));

        var reloaded = new MusicController(settings, dir);
        Assert.Equal(new[] { new KeyValuePair<string, string>("stealth", "stealth.ogg") }, reloaded.SortedItems());
    }

    [Fact]
    public void GetAudio_returns_cached_mono_24k_audio()
    {
        var (music, _, dir) = New();
        var stereo = new float[16000];                     // 1 s of stereo at 8 kHz
        for (int i = 0; i < 8000; i++)
        {
            stereo[i * 2] = 0.5f;
            stereo[i * 2 + 1] = 0.25f;
        }
        TestAudio.WriteWav(Path.Combine(dir, "bed.wav"), stereo, 8000, channels: 2);
        music.Add("bed", "bed.wav");

        var clip = music.GetAudio("BED");

        Assert.NotNull(clip);
        Assert.Equal(24000, clip!.Value.SampleRate);
        Assert.Equal(1, clip.Value.Channels);
        Assert.Equal(24000, clip.Value.Frames);
        Assert.Equal(0.375f, clip.Value.Samples[5000], 3);          // channel average
        Assert.Same(clip.Value.Samples, music.GetAudio("bed")!.Value.Samples);   // cached

        music.ClearCache();
        Assert.NotSame(clip.Value.Samples, music.GetAudio("bed")!.Value.Samples);
    }

    private static void AddSecondOfMusic(MusicController music, string dir, string name)
    {
        TestAudio.WriteWav(Path.Combine(dir, name + ".wav"), new float[8000], 8000);   // 24000 samples decoded
        music.Add(name, name + ".wav");
    }

    [Fact]
    public void The_cache_drops_the_least_recently_used_clip_when_full()
    {
        var (music, _, dir) = New();
        music.CacheBudgetSamples = 50_000;                 // room for two 1 s clips
        foreach (var n in new[] { "a", "b", "c" }) AddSecondOfMusic(music, dir, n);

        var a = music.GetAudio("a")!.Value.Samples;
        var b = music.GetAudio("b")!.Value.Samples;
        Assert.Same(a, music.GetAudio("a")!.Value.Samples);   // a is now the most recent
        music.GetAudio("c");                                   // pushes out b

        Assert.Equal(48_000, music.CachedSamples);
        Assert.Same(a, music.GetAudio("a")!.Value.Samples);
        Assert.NotSame(b, music.GetAudio("b")!.Value.Samples);
    }

    [Fact]
    public void A_clip_larger_than_the_budget_is_kept_alone_until_another_plays()
    {
        var (music, _, dir) = New();
        music.CacheBudgetSamples = 10_000;
        AddSecondOfMusic(music, dir, "big");
        AddSecondOfMusic(music, dir, "other");

        var big = music.GetAudio("big")!.Value.Samples;
        Assert.Same(big, music.GetAudio("big")!.Value.Samples);   // not decoded again
        Assert.Equal(24_000, music.CachedSamples);

        music.GetAudio("other");
        Assert.Equal(24_000, music.CachedSamples);                 // big made room
        Assert.NotSame(big, music.GetAudio("big")!.Value.Samples);
    }

    [Fact]
    public void Removing_an_entry_frees_its_cache_space()
    {
        var (music, _, dir) = New();
        AddSecondOfMusic(music, dir, "a");
        music.GetAudio("a");

        Assert.True(music.Remove("a"));
        Assert.Equal(0, music.CachedSamples);
    }

    [Fact]
    public void Preloading_stops_at_the_budget_without_pushing_clips_out()
    {
        var (music, _, dir) = New();
        music.CacheBudgetSamples = 50_000;
        foreach (var n in new[] { "a", "b", "c" }) AddSecondOfMusic(music, dir, n);

        music.Prewarm();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (music.CachedSamples < 48_000 && DateTime.UtcNow < deadline) Thread.Sleep(10);
        Thread.Sleep(100);                                     // give a third load the chance to (wrongly) happen

        Assert.Equal(48_000, music.CachedSamples);
    }

    [Fact]
    public void Unknown_names_and_missing_files_give_null()
    {
        var (music, _, _) = New();
        music.Add("ghost", "ghost.ogg");

        Assert.Null(music.GetAudio("nope"));
        Assert.Null(music.GetAudio("ghost"));
        Assert.Null(music.FindPath(""));
    }

    [Fact]
    public void ListFiles_shows_audio_files_only()
    {
        var (music, _, dir) = New();
        foreach (var f in new[] { "b.ogg", "a.mp3", "readme.txt" }) File.WriteAllText(Path.Combine(dir, f), "x");

        Assert.Equal(new[] { "a.mp3", "b.ogg" }, music.ListFiles());
    }
}
