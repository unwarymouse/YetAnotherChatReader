namespace Yacr.Core.Voices;

/// <summary>One selectable voice. <see cref="Kind"/> names the engine,
/// <see cref="Id"/> is unique within that engine.</summary>
public sealed record VoiceInfo(string Kind, string Id, string Label)
{
    /// <summary>Model file for file-based engines (Piper).</summary>
    public string? FilePath { get; init; }

    /// <summary>Persisted form: <c>kind:id</c>.</summary>
    public string FullId => VoiceIds.Make(Kind, Id);
}
