using Xunit;
using Yacr.Core.Settings;
using Yacr.Core.Voices;

namespace Yacr.Tests;

public class VoiceControllerTests
{
    private static (VoiceController Ctl, FakeEngine Piper, FakeEngine Sapi, SettingsStore Settings) Make()
    {
        var settings = new SettingsStore(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
        var piper = new FakeEngine("piper", "[Piper]");
        piper.VoicesToReturn.Add(new VoiceInfo("piper", "en_US-lessac-medium.onnx", "[Piper] en_US-lessac-medium  (English)"));
        piper.VoicesToReturn.Add(new VoiceInfo("piper", "en_US-ryan-medium.onnx", "[Piper] en_US-ryan-medium  (English)"));
        var sapi = new FakeEngine("sapi", "[SAPI]");
        sapi.VoicesToReturn.Add(new VoiceInfo("sapi", "Microsoft David Desktop", "[SAPI] Microsoft David Desktop - English (United States)"));
        var ctl = new VoiceController(settings, new ITtsEngine[] { piper, sapi }, @"C:\voices");
        return (ctl, piper, sapi, settings);
    }

    [Fact]
    public void Refresh_lists_all_engines_in_order_by_default()
    {
        var (ctl, _, _, _) = Make();

        var voices = ctl.Refresh();

        Assert.Equal(3, voices.Count);
        Assert.Equal("piper", voices[0].Kind);
        Assert.Equal("sapi", voices[2].Kind);
        Assert.Same(voices, ctl.Voices);
    }

    [Fact]
    public void SetShown_false_hides_an_engine_and_persists()
    {
        var (ctl, _, _, settings) = Make();

        ctl.SetShown("sapi", false);

        Assert.DoesNotContain(ctl.Voices, v => v.Kind == "sapi");
        Assert.False(settings.GetBool("show_sapi_voices", true));
        Assert.False(ctl.IsShown("sapi"));
        Assert.True(ctl.IsShown("piper"));
    }

    [Fact]
    public void Unavailable_engine_contributes_no_voices()
    {
        var (ctl, piper, _, _) = Make();
        piper.IsAvailable = false;

        ctl.Refresh();

        Assert.All(ctl.Voices, v => Assert.Equal("sapi", v.Kind));
    }

    [Fact]
    public void FindById_resolves_kind_and_id()
    {
        var (ctl, _, _, _) = Make();
        ctl.Refresh();

        Assert.Equal("[Piper] en_US-ryan-medium  (English)",
            ctl.FindById("piper:en_US-ryan-medium.onnx")!.Label);
        Assert.Null(ctl.FindById("piper:missing.onnx"));
        Assert.Null(ctl.FindById(""));
    }

    [Fact]
    public void FindById_reaches_voices_the_engine_has_but_does_not_list_unless_the_engine_is_hidden()
    {
        var (ctl, _, sapi, _) = Make();
        sapi.Unlisted.Add(new VoiceInfo("sapi", "Other", "[SAPI] Other"));
        ctl.Refresh();

        Assert.Equal("[SAPI] Other", ctl.FindById("sapi:Other")!.Label);
        Assert.DoesNotContain(ctl.Voices, v => v.Id == "Other");
        Assert.Null(ctl.FindByChatName("Other"));          // chatters pick from the list

        ctl.SetShown("sapi", false);
        Assert.Null(ctl.FindById("sapi:Other"));
    }

    [Theory]
    [InlineData("en_US-lessac-medium.onnx", "en_US-lessac-medium.onnx")]            // 1. exact id
    [InlineData("EN_us-RYAN-medium", "en_US-ryan-medium.onnx")]       // 2. stripped label
    [InlineData("david", "Microsoft David Desktop")]                                // 3. label substring
    [InlineData("ryan", "en_US-ryan-medium.onnx")]                    // 3. label substring
    public void FindByChatName_matches_forgivingly(string query, string expectedId)
    {
        var (ctl, _, _, _) = Make();
        ctl.Refresh();

        Assert.Equal(expectedId, ctl.FindByChatName(query)!.Id);
    }

    [Fact]
    public void FindByChatName_returns_null_for_blank_or_unknown()
    {
        var (ctl, _, _, _) = Make();
        ctl.Refresh();

        Assert.Null(ctl.FindByChatName("   "));
        Assert.Null(ctl.FindByChatName(null));
        Assert.Null(ctl.FindByChatName("zzzz"));
    }

    [Theory]
    [InlineData("[Piper] en_US-lessac-medium  (English)", "en_US-lessac-medium")]
    [InlineData("[SAPI] Microsoft David Desktop - English (United States)", "Microsoft David Desktop - English")]
    [InlineData("plain", "plain")]
    public void StripLabelDecorations_drops_prefix_and_language(string label, string expected)
    {
        Assert.Equal(expected, VoiceController.StripLabelDecorations(label));
    }

    [Fact]
    public void CountByKind_and_SaveSelected_and_EngineFor()
    {
        var (ctl, piper, _, settings) = Make();
        ctl.Refresh();

        Assert.Equal(2, ctl.CountByKind()["piper"]);
        Assert.Equal(1, ctl.CountByKind()["sapi"]);

        ctl.SaveSelected(ctl.Voices[1]);
        Assert.Equal("piper:en_US-ryan-medium.onnx", settings.GetStr("voice_name"));

        Assert.Same(piper, ctl.EngineFor("piper"));
        Assert.Null(ctl.EngineFor("edge"));
    }
}
