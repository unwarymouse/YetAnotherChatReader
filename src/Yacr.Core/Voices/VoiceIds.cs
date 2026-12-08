namespace Yacr.Core.Voices;

/// <summary>Helpers for the persisted <c>kind:id</c> voice identity.</summary>
public static class VoiceIds
{
    public const string DefaultKind = "piper";

    /// <summary>Parse <c>kind:id</c>. A bare string is treated as a Piper id.</summary>
    public static (string Kind, string Id) Parse(string? s)
    {
        if (string.IsNullOrEmpty(s)) return (DefaultKind, "");
        int colon = s.IndexOf(':');
        if (colon < 0) return (DefaultKind, s);
        return (s[..colon].ToLowerInvariant(), s[(colon + 1)..]);
    }

    public static string Make(string kind, string id) => $"{kind}:{id}";
}
