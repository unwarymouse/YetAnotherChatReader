using Xunit;
using Yacr.Core.InlineTags;
using Yacr.Core.Voices;

namespace Yacr.Tests;

public class CursorStateTests
{
    private static readonly VoiceInfo Main = new("fake", "main", "[Fake] Main");
    private static readonly VoiceInfo Bob = new("fake", "bob", "[Fake] Bob");

    private static CursorState New() => new(Main, 100, 1.0);

    [Fact]
    public void Starts_at_the_defaults()
    {
        var ctx = New();

        Assert.Same(Main, ctx.CurVoice);
        Assert.Equal(100, ctx.CurSpeed);
        Assert.Equal(1.0, ctx.CurVolume);
        Assert.Equal(0.0, ctx.CurPan);
        Assert.Empty(ctx.CurEffects);
    }

    [Fact]
    public void Standalone_cursors_survive_a_voice_change()
    {
        var ctx = New();
        ctx.SetSpeedCursor("slow");
        ctx.SetVolumeCursor(0.5);
        ctx.SetPanCursor(-1);
        ctx.SetEffectCursor(new[] { "radio" });

        ctx.ApplyVoiceChange(Bob);

        Assert.Same(Bob, ctx.CurVoice);
        Assert.Equal(70, ctx.CurSpeed);
        Assert.Equal(0.5, ctx.CurVolume);
        Assert.Equal(-1, ctx.CurPan);
        Assert.Equal(new[] { "radio" }, ctx.CurEffects);
    }

    [Fact]
    public void Modifiers_tied_to_a_voice_revert_when_the_voice_changes_or_closes()
    {
        var ctx = New();

        ctx.ApplyVoiceChange(Bob, speedValue: "fast", volumeValue: 0.4, panValue: 1.0,
            effectValues: new[] { "echo", "radio" });
        Assert.Equal(130, ctx.CurSpeed);
        Assert.Equal(0.4, ctx.CurVolume);
        Assert.Equal(1.0, ctx.CurPan);
        Assert.Equal(new[] { "echo", "radio" }, ctx.CurEffects);

        ctx.CloseVoice();
        Assert.Same(Main, ctx.CurVoice);
        Assert.Equal(100, ctx.CurSpeed);
        Assert.Equal(1.0, ctx.CurVolume);
        Assert.Equal(0.0, ctx.CurPan);
        Assert.Empty(ctx.CurEffects);
    }

    [Fact]
    public void A_standalone_cursor_set_after_a_tied_one_is_no_longer_tied()
    {
        var ctx = New();
        ctx.ApplyVoiceChange(Bob, speedValue: "fast");
        ctx.SetSpeedCursor("slow");

        ctx.CloseVoice();

        Assert.Equal(70, ctx.CurSpeed);
    }

    [Fact]
    public void Unknown_speed_preset_falls_back_to_the_default_speed()
    {
        var ctx = new CursorState(Main, 115, 1.0);

        ctx.SetSpeedCursor("warp");
        Assert.Equal(115, ctx.CurSpeed);

        ctx.ApplyVoiceChange(Bob, speedValue: "warp");
        Assert.Equal(115, ctx.CurSpeed);
    }

    [Fact]
    public void Close_methods_restore_defaults()
    {
        var ctx = new CursorState(Main, 100, 0.8, defaultPan: 0.25);
        ctx.SetSpeedCursor("fast");
        ctx.SetVolumeCursor(2.0);
        ctx.SetPanCursor(-0.5);

        ctx.CloseSpeed();
        ctx.CloseVolume();
        ctx.ClosePan();

        Assert.Equal(100, ctx.CurSpeed);
        Assert.Equal(0.8, ctx.CurVolume);
        Assert.Equal(0.25, ctx.CurPan);
    }

    [Fact]
    public void CloseEffect_removes_one_effect_a_pitch_family_or_everything()
    {
        var ctx = New();
        ctx.SetEffectCursor(new[] { "radio", "echo", "pitch_demon" });

        ctx.CloseEffect("ECHO");
        Assert.Equal(new[] { "radio", "pitch_demon" }, ctx.CurEffects);

        ctx.CloseEffect("pitch");
        Assert.Equal(new[] { "radio" }, ctx.CurEffects);

        ctx.CloseEffect("fart");                       // not an effect: no change
        Assert.Equal(new[] { "radio" }, ctx.CurEffects);

        ctx.SetEffectCursor(new[] { "radio", "echo" });
        ctx.CloseEffect("effect");
        Assert.Empty(ctx.CurEffects);

        ctx.SetEffectCursor(new[] { "hall" });
        ctx.CloseEffect();
        Assert.Empty(ctx.CurEffects);
    }

    [Fact]
    public void Removing_the_last_tied_effect_unties_the_chain()
    {
        var ctx = New();
        ctx.ApplyVoiceChange(Bob, effectValues: new[] { "radio" });
        ctx.CloseEffect("radio");
        ctx.SetEffectCursor(new[] { "echo" });        // standalone now

        ctx.CloseVoice();

        Assert.Equal(new[] { "echo" }, ctx.CurEffects);
    }

    [Fact]
    public void An_empty_effect_list_on_a_voice_change_counts_as_no_effects()
    {
        var ctx = New();
        ctx.ApplyVoiceChange(Bob, effectValues: new[] { "radio" });

        ctx.ApplyVoiceChange(Main, effectValues: Array.Empty<string>());

        Assert.Empty(ctx.CurEffects);                  // tied chain reverted
    }
}
