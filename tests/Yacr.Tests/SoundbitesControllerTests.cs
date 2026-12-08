using Xunit;
using Yacr.Core.Settings;
using Yacr.Core.Soundbites;

namespace Yacr.Tests;

public class SoundbitesControllerTests
{
    private sealed class Rig
    {
        public readonly string Dir = TestDirs.NewTempDir();
        public readonly SettingsStore Settings;
        public double Clock = 100;

        public Rig()
        {
            Settings = new SettingsStore(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
        }

        public SoundbitesController New(int seed = 1) => new(Settings, Dir, () => Clock, new Random(seed));

        public void Touch(params string[] files)
        {
            foreach (var f in files) File.WriteAllText(Path.Combine(Dir, f), "x");
        }
    }

    [Fact]
    public void Defaults_match_the_python_app()
    {
        var sb = new Rig().New();

        Assert.False(sb.Enabled);
        Assert.Equal(0, sb.PerUserCooldown);
        Assert.Equal(10, sb.PauseMaxSeconds);
        Assert.Equal(30, sb.WaitMaxSeconds);
        Assert.Equal(200, sb.VolumeMaxPct);
        Assert.Equal(100, sb.MvolumeMaxPct);
        Assert.Equal(10, sb.MaxTagsPerMessage);
        Assert.Empty(sb.Entries);
    }

    [Fact]
    public void Settings_persist_and_clamp()
    {
        var rig = new Rig();
        var sb = rig.New();

        sb.SetEnabled(true);
        sb.SetPerUserCooldown(-5);
        sb.SetPauseMaxSeconds(0);
        sb.SetVolumeMaxPct(150);
        sb.SetMaxTagsPerMessage(4);
        sb.Entries.Add(new SoundbiteEntry("fart", "fart1.ogg", 3));
        sb.Save();
        sb.Aliases.Add(("farts", "fart"));
        sb.SaveAliases();

        var again = rig.New();
        Assert.True(again.Enabled);
        Assert.Equal(0, again.PerUserCooldown);
        Assert.Equal(1, again.PauseMaxSeconds);
        Assert.Equal(150, again.VolumeMaxPct);
        Assert.Equal(4, again.MaxTagsPerMessage);
        Assert.Equal(new SoundbiteEntry("fart", "fart1.ogg", 3), Assert.Single(again.Entries));
        Assert.Equal(("farts", "fart"), Assert.Single(again.Aliases));
    }

    [Fact]
    public void FindPath_resolves_names_case_insensitively_and_through_aliases()
    {
        var rig = new Rig();
        rig.Touch("fart1.ogg");
        var sb = rig.New();
        sb.Entries.Add(new SoundbiteEntry("Fart", "fart1.ogg"));
        sb.Entries.Add(new SoundbiteEntry("ghost", "missing.ogg"));
        sb.Aliases.Add(("Toot", "fart"));

        Assert.Equal(Path.Combine(rig.Dir, "fart1.ogg"), sb.FindPath("FART"));
        Assert.Equal(Path.Combine(rig.Dir, "fart1.ogg"), sb.FindPath(" toot "));
        Assert.Null(sb.FindPath("ghost"));        // file is not on disk
        Assert.Null(sb.FindPath("nope"));
        Assert.Null(sb.FindPath(""));
        Assert.Equal("fart", sb.ResolveName("TOOT"));
        Assert.Equal("other", sb.ResolveName("other"));

        sb.Entries.Add(new SoundbiteEntry("toot", "fart1.ogg"));   // a soundbite beats an alias
        Assert.Equal("TOOT", sb.ResolveName("TOOT"));
    }

    [Fact]
    public void Pools_pick_among_files_in_proportion_to_weight()
    {
        var rig = new Rig();
        rig.Touch("common.ogg", "rare.ogg");
        var sb = rig.New(seed: 42);
        sb.Entries.Add(new SoundbiteEntry("laugh", "common.ogg", 9));
        sb.Entries.Add(new SoundbiteEntry("laugh", "rare.ogg", 1));

        var picks = Enumerable.Range(0, 2000).Select(_ => Path.GetFileName(sb.FindPath("laugh")!)).ToList();

        int rare = picks.Count(p => p == "rare.ogg");
        Assert.InRange(rare, 120, 290);           // about 10%
        Assert.Equal(2000 - rare, picks.Count(p => p == "common.ogg"));
    }

    [Fact]
    public void Cooldown_blocks_until_it_expires()
    {
        var rig = new Rig();
        var sb = rig.New();
        Assert.False(sb.IsOnCooldown("alice").Blocked);     // cooldown off

        sb.SetPerUserCooldown(30);
        sb.MarkTriggered(" Alice ");
        rig.Clock += 10;

        var (blocked, remaining) = sb.IsOnCooldown("ALICE");
        Assert.True(blocked);
        Assert.Equal(20, remaining, 6);
        Assert.False(sb.IsOnCooldown("bob").Blocked);

        rig.Clock += 21;
        Assert.False(sb.IsOnCooldown("alice").Blocked);

        sb.MarkTriggered("alice");
        sb.ClearCooldownFor("Alice");
        Assert.False(sb.IsOnCooldown("alice").Blocked);
    }

    [Fact]
    public void Disabling_clears_cooldowns()
    {
        var rig = new Rig();
        var sb = rig.New();
        sb.SetEnabled(true);
        sb.SetPerUserCooldown(30);
        sb.MarkTriggered("alice");

        sb.SetEnabled(false);

        Assert.False(sb.IsOnCooldown("alice").Blocked);
    }

    [Fact]
    public void UniqueNames_and_ListFiles()
    {
        var rig = new Rig();
        rig.Touch("b.ogg", "a.WAV", "notes.txt", "c.mp3");
        var sb = rig.New();
        sb.Entries.Add(new SoundbiteEntry("Zap", "b.ogg"));
        sb.Entries.Add(new SoundbiteEntry("alpha", "a.WAV"));
        sb.Entries.Add(new SoundbiteEntry("zap", "c.mp3"));

        Assert.Equal(new[] { "alpha", "Zap" }, sb.UniqueNames());
        Assert.Equal(new[] { "a.WAV", "b.ogg", "c.mp3" }, sb.ListFiles());
    }

    [Fact]
    public void Loader_drops_malformed_entries_and_defaults_the_weight()
    {
        var path = Path.Combine(TestDirs.NewTempDir(), "settings.json");
        File.WriteAllText(path, """
        { "chat_soundbites": [ ["fart", "f.ogg"], ["boom", "b.ogg", 5], ["bad"], ["", "x.ogg"],
                               ["w", "w.ogg", "nope"], ["neg", "n.ogg", -3], 7 ],
          "chat_soundbite_aliases": [ ["a", "b"], ["", "c"], ["only"] ] }
        """);
        var sb = new SoundbitesController(new SettingsStore(path), TestDirs.NewTempDir());

        Assert.Equal(new[]
        {
            new SoundbiteEntry("fart", "f.ogg", 1), new SoundbiteEntry("boom", "b.ogg", 5),
            new SoundbiteEntry("w", "w.ogg", 1), new SoundbiteEntry("neg", "n.ogg", 1),
        }, sb.Entries);
        Assert.Equal(("a", "b"), Assert.Single(sb.Aliases));
    }
}
