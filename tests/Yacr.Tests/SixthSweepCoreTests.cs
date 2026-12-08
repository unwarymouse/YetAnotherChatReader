using Xunit;
using Yacr.Core.Chat;
using Yacr.Core.InlineTags;
using Yacr.Core.Settings;
using Yacr.Core.Soundbites;

namespace Yacr.Tests;

/// <summary>Regressions from the sixth bug sweep (Yacr.Core).</summary>
public class SixthSweepCoreTests
{
    private static SettingsStore NewSettings() =>
        new(Path.Combine(TestDirs.NewTempDir(), "settings.json"));

    // InlineTags.md: "Bare *mpan* re-centers", "Bare *mdsp* clears the
    // music DSP", "Bare *mpause* / *mfadeout* / *mfadein* defaults to 1
    // second", "*mvolume* ... Default 0.5 when bare". They used to be read
    // as soundbite names and silently did nothing.
    [Theory]
    [InlineData("*mvolume*", "mvolume")]
    [InlineData("*mpan*", "mpan")]
    [InlineData("*MDSP*", "mdsp")]
    [InlineData("*mpause*", "mpause")]
    [InlineData("*mfadeout*", "mfadeout")]
    [InlineData("*mfadein*", "mfadein")]
    public void Bare_music_modifiers_are_directives_not_soundbites(string text, string name)
    {
        var segments = TagParser.SplitMessage(text);

        var tag = Assert.IsType<TagSegment>(segments[1]);
        Assert.Equal(new DirectivePart(name, ""), tag.Part);
    }

    [Fact]
    public void Bare_music_modifiers_use_their_documented_defaults()
    {
        Assert.Equal(new SetMusicVolumeAction(0.5), Directives.Dispatch("mvolume", ""));
        Assert.Equal(new SetMusicPanAction(0.0), Directives.Dispatch("mpan", ""));
        Assert.Equal(new SetMusicDspAction(null), Directives.Dispatch("mdsp", ""));
        Assert.Equal(new MusicPauseAction(1.0), Directives.Dispatch("mpause", ""));
        Assert.Equal(new MusicFadeoutAction(1.0), Directives.Dispatch("mfadeout", ""));
        Assert.Equal(new MusicFadeinConfigAction(1.0), Directives.Dispatch("mfadein", ""));
    }

    [Fact]
    public void A_bare_music_modifier_inside_a_compound_is_a_directive()
    {
        var segments = TagParser.SplitMessage("*music:chase,mfadein*");

        var compound = Assert.IsType<CompoundSegment>(segments[1]);
        Assert.Equal(new TagPart[] { new DirectivePart("music", "chase"), new DirectivePart("mfadein", "") },
            compound.Parts);
    }

    // BetterTTV's global set has emotes such as "D:", ":tf:", "(ditto)"
    // and "c!". Matching only the punctuation-trimmed word ("D", "tf")
    // never found them, so they were read aloud.
    [Theory]
    [InlineData("D: no way", "no way")]
    [InlineData("lol :tf: ok", "lol ok")]
    [InlineData("(ditto) same", "same")]
    [InlineData("monkaS, wow", "wow")]
    public void Third_party_emotes_with_punctuation_in_their_code_are_removed(string text, string expected)
    {
        var filter = new ChatFilterPipeline(NewSettings());
        filter.UpdateEmotes(new HashSet<string>(), new HashSet<string> { "D:", ":tf:", "(ditto)", "monkaS" },
            new HashSet<string>());

        Assert.Equal(expected, filter.BuildSpeechBody(text, ""));
    }

    [Fact]
    public void A_word_that_only_contains_an_emote_code_is_kept()
    {
        var filter = new ChatFilterPipeline(NewSettings());
        filter.UpdateEmotes(new HashSet<string>(), new HashSet<string> { "D:" }, new HashSet<string>());

        Assert.Equal("D", filter.BuildSpeechBody("D", ""));
    }

    // The Other tab allows pause/wait caps of 1-30 s, volume 1-300 %,
    // music volume 1-200 % and 1-20 tags (InlineTags.md: "range 1-30 s",
    // "Outside that range clamps"). A hand-edited or imported settings
    // file used to raise the caps past those ceilings, e.g. a 600 s cap
    // let one *pause:600* hold the speech queue for ten minutes.
    [Fact]
    public void Soundbite_limits_from_settings_are_kept_to_the_editor_ranges()
    {
        var settings = NewSettings();
        settings.SetInt("chat_soundbite_pause_max", 600);
        settings.SetInt("chat_soundbite_wait_max", 600);
        settings.SetInt("chat_soundbite_volume_max_pct", 1000);
        settings.SetInt("chat_soundbite_mvolume_max_pct", 1000);
        settings.SetInt("chat_soundbite_max_tags", 99);

        var sb = new SoundbitesController(settings, TestDirs.NewTempDir());

        Assert.Equal(30, sb.PauseMaxSeconds);
        Assert.Equal(30, sb.WaitMaxSeconds);
        Assert.Equal(300, sb.VolumeMaxPct);
        Assert.Equal(200, sb.MvolumeMaxPct);
        Assert.Equal(20, sb.MaxTagsPerMessage);
    }

    [Fact]
    public void Soundbite_limit_setters_keep_to_the_editor_ranges()
    {
        var settings = NewSettings();
        var sb = new SoundbitesController(settings, TestDirs.NewTempDir());

        sb.SetPauseMaxSeconds(600);
        sb.SetWaitMaxSeconds(0);
        sb.SetVolumeMaxPct(1000);
        sb.SetMvolumeMaxPct(1000);
        sb.SetMaxTagsPerMessage(99);

        Assert.Equal(30, sb.PauseMaxSeconds);
        Assert.Equal(1, sb.WaitMaxSeconds);
        Assert.Equal(300, sb.VolumeMaxPct);
        Assert.Equal(200, sb.MvolumeMaxPct);
        Assert.Equal(20, sb.MaxTagsPerMessage);
        Assert.Equal(30, settings.GetInt("chat_soundbite_pause_max", 0));
    }
}
