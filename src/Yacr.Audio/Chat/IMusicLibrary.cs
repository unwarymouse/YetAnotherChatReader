using Yacr.Core;

namespace Yacr.Audio.Chat;

/// <summary>Where <c>*music:name*</c> finds its clip.</summary>
public interface IMusicLibrary
{
    /// <summary>The clip for a chatter-typed name, or null when unknown.</summary>
    AudioClip? GetAudio(string? name);

    /// <summary>Configured music gain, 0..1.</summary>
    double Gain { get; }
}
