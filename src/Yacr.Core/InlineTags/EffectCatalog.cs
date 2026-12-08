namespace Yacr.Core.InlineTags;

/// <summary>One DSP effect. Parameterized effects (the pitch presets)
/// share a <see cref="ParamName"/> and are picked by <see cref="ParamValue"/>:
/// <c>*pitch:demon*</c> selects <c>pitch_demon</c>.</summary>
public sealed record EffectInfo(string Name, string Description, string ParamName = "", string ParamValue = "");

/// <summary>The names of every DSP effect and the groupings the tag
/// parser needs. The audio code that implements them lives in
/// <c>Yacr.Audio</c>; a test there checks the two stay in step.</summary>
public static class EffectCatalog
{
    public static readonly IReadOnlyList<EffectInfo> Effects = new EffectInfo[]
    {
        new("radio", "AM-radio bandpass (300-3000 Hz) + soft-clip warmth."),
        new("phone", "POTS-bandwidth bandpass (300-3400 Hz). Phone call feel."),
        new("muffled", "Lowpass at 600 Hz. Through-a-pillow / behind-a-wall."),
        new("tinny", "Highpass at 2 kHz. Tiny laptop speaker / pocket radio."),
        new("megaphone", "Midrange bandpass + hard-clip crunch. Shouty, not warm."),
        new("old", "Narrow bandpass + crackle. 1920s phonograph feel."),
        new("whisper", "Highpass + envelope-modulated breath noise + level cut."),
        new("nasal", "Midrange (1200-2800 Hz) emphasis + softened highs."),
        new("walkie", "Tactical comms: tight bandpass + tanh + squelch clicks."),
        new("bass", "Low-shelf +6 dB below 200 Hz. Adds bottom, keeps body."),
        new("treble", "High-shelf +6 dB above 4 kHz. Adds air, keeps body."),
        new("clip", "Hard digital clipping at +12 dB. Over-amplified wav feel."),
        new("overdrive", "Asymmetric soft-knee saturation. Guitar-amp warm distortion."),
        new("robot", "Ring modulation with 30 Hz carrier. Metallic timbre."),
        new("tremolo", "Amplitude modulation at 5 Hz. Pulsing volume."),
        new("vibrato", "5 Hz pitch modulation via fractional delay. Sister to tremolo."),
        new("flanger", "Slow LFO sweep on a short delay. Swooshy comb-filter sweep."),
        new("chop", "8 Hz square-wave gating. Hard on/off chops vs tremolo."),
        new("bitcrush", "6-bit quantize + 4x decimation. Lo-fi digital crunch."),
        new("underwater", "Heavy lowpass + slow wobble. Submerged/liquid feel."),
        new("cave", "Chained delay-tap reverb. No external IR file."),
        new("hall", "Long reverb tail (~1.9 s). Concert-hall vs cave's grotto."),
        new("echo", "Single 250 ms echo tap. Lighter than cave's tail."),
        new("slapback", "Single 80 ms delay, no feedback. 50s rockabilly vocal."),
        new("stutter", "Prepend 3 repeats of the first 100 ms. h-h-h-hello."),
        new("reverse", "Play audio backward."),
        new("pitch_high", "Pitch up 1.3x via sample-rate trick.", "pitch", "high"),
        new("pitch_low", "Pitch down 0.7x via sample-rate trick.", "pitch", "low"),
        new("pitch_chipmunk", "Extreme pitch up 1.6x. More cartoonish than pitch:high.", "pitch", "chipmunk"),
        new("pitch_demon", "Extreme pitch down 0.55x. Slow growl, deeper than pitch:low.", "pitch", "demon"),
    };

    /// <summary>Every canonical effect name.</summary>
    public static readonly HashSet<string> Names =
        Effects.Select(e => e.Name).ToHashSet(StringComparer.Ordinal);

    /// <summary>Effects written as a bare tag: <c>*radio*</c>.</summary>
    public static readonly HashSet<string> BareNames =
        Effects.Where(e => e.ParamName.Length == 0).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);

    /// <summary>Directive names that take a preset value: <c>pitch</c>.</summary>
    public static readonly HashSet<string> ParamNames =
        Effects.Where(e => e.ParamName.Length > 0).Select(e => e.ParamName).ToHashSet(StringComparer.Ordinal);

    /// <summary>param name -> preset value -> canonical effect name.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ParamLookup =
        Effects.Where(e => e.ParamName.Length > 0)
            .GroupBy(e => e.ParamName, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyDictionary<string, string>)g.ToDictionary(
                    e => e.ParamValue.ToLowerInvariant(), e => e.Name, StringComparer.Ordinal),
                StringComparer.Ordinal);

    /// <summary>Names accepted by a closing tag: <c>*/radio*</c>,
    /// <c>*/pitch*</c>, and <c>*/effect*</c> (clear all).</summary>
    public static readonly HashSet<string> CloseNames =
        BareNames.Concat(ParamNames).Append("effect").ToHashSet(StringComparer.Ordinal);

    /// <summary>Music modifiers that also work bare, with a default value:
    /// <c>*mpan*</c> re-centers, <c>*mdsp*</c> clears, <c>*mvolume*</c> is
    /// 0.5, <c>*mpause*</c> / <c>*mfadeout*</c> / <c>*mfadein*</c> take 1 s.</summary>
    public static readonly IReadOnlySet<string> BareMusicDirectives =
        new HashSet<string>(StringComparer.Ordinal) { "mvolume", "mpan", "mdsp", "mpause", "mfadeout", "mfadein" };

    /// <summary>Bare words that are directives rather than soundbite names.</summary>
    public static readonly HashSet<string> ReservedBareDirectives =
        BareNames.Append("slow").Append("fast").Concat(BareMusicDirectives).ToHashSet(StringComparer.Ordinal);
}
