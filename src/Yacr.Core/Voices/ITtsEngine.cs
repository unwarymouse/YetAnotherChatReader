namespace Yacr.Core.Voices;

/// <summary>A TTS backend: voice discovery plus synthesis.</summary>
public interface ITtsEngine : IDisposable
{
    /// <summary>Matches <see cref="VoiceInfo.Kind"/>, e.g. "piper".</summary>
    string Kind { get; }

    /// <summary>Dropdown label prefix, e.g. "[Piper]".</summary>
    string LabelPrefix { get; }

    /// <summary>True when the engine's runtime pieces are present.</summary>
    bool IsAvailable { get; }

    IReadOnlyList<VoiceInfo> Discover();

    /// <summary>A voice this engine has but <see cref="Discover"/> left
    /// out of the list (Edge lists only the chosen languages). Saved
    /// voices, such as a chatter's custom voice, still resolve through it.</summary>
    VoiceInfo? FindUnlisted(string id) => null;

    /// <summary>Synthesize <paramref name="text"/>. <paramref name="sliderSpeed"/>
    /// is the raw 50..200 UI value (100 = normal). Returns null when no
    /// audio was produced; throws on failure.</summary>
    AudioClip? Synth(string text, VoiceInfo voice, int sliderSpeed);
}
