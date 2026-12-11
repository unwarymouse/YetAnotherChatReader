using System.Text.RegularExpressions;
using Yacr.Core.Chat;
using Yacr.Core.Settings;
using Yacr.Core.Text;

namespace Yacr.Core.InlineTags;

/// <summary>Streamer-defined macros: <c>*preset:hype*</c> expands to
/// <c>*voice:announcer,fast,megaphone*</c> before the message is parsed.
/// Expansion is single-pass; unknown names are left as typed.</summary>
public sealed partial class PresetsController
{
    public const int BodyMaxLength = 200;
    private const string SettingsKey = "chat_inline_presets";

    private readonly SettingsStore _settings;

    public PresetsController(SettingsStore settings)
    {
        _settings = settings;
        Presets = new Dictionary<string, string>(StringComparer.Ordinal);
        ReloadFromSettings();
    }

    [GeneratedRegex(@"^[A-Za-z0-9_]+$")]
    private static partial Regex NameRegex();

    [GeneratedRegex(@"(?<!\*)\*preset:([A-Za-z0-9_]+)\*(?!\*)")]
    private static partial Regex PresetTagRegex();

    /// <summary>lower-case name -> tag body (no asterisks).</summary>
    public Dictionary<string, string> Presets { get; private set; }

    public void Save() => _settings.SaveStringMap(SettingsKey, Presets);

    /// <summary>Hand-edited or imported entries that the editor would
    /// reject are dropped: their tag could never parse.</summary>
    public void ReloadFromSettings() => Presets = _settings.LoadStringMap(SettingsKey)
        .Where(kv => ValidateName(kv.Key) && ValidateBody(kv.Value))
        .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);

    public static bool ValidateName(string? name) =>
        !string.IsNullOrEmpty(name) && NameRegex().IsMatch(name);

    public static bool ValidateBody(string? body) =>
        !string.IsNullOrEmpty(body) && body.PyStrip().Length > 0 && body.IndexOfAny(['*', '\r', '\n']) < 0 && Text.PyText.Length(body) <= BodyMaxLength;

    public bool Add(string name, string body)
    {
        if (!ValidateName(name) || !ValidateBody(body)) return false;
        string key = name.ToLowerInvariant();
        if (Presets.ContainsKey(key)) return false;
        Presets[key] = body;
        Save();
        return true;
    }

    public bool Update(string name, string body)
    {
        if (!ValidateName(name) || !ValidateBody(body)) return false;
        string key = name.ToLowerInvariant();
        if (!Presets.ContainsKey(key)) return false;
        Presets[key] = body;
        Save();
        return true;
    }

    public bool Rename(string oldName, string newName, string body)
    {
        if (!ValidateName(oldName) || !ValidateName(newName) || !ValidateBody(body)) return false;
        string oldKey = oldName.ToLowerInvariant();
        string newKey = newName.ToLowerInvariant();
        if (!Presets.ContainsKey(oldKey)) return false;
        if (newKey != oldKey && Presets.ContainsKey(newKey)) return false;
        Presets.Remove(oldKey);
        Presets[newKey] = body;
        Save();
        return true;
    }

    public bool Remove(string? name)
    {
        if (!Presets.Remove((name ?? "").ToLowerInvariant())) return false;
        Save();
        return true;
    }

    public string? Get(string? name) => Presets.GetValueOrDefault((name ?? "").ToLowerInvariant());

    public List<KeyValuePair<string, string>> SortedItems() =>
        Presets.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();

    public string ExpandInText(string text)
    {
        if (Presets.Count == 0 || string.IsNullOrEmpty(text)) return text;
        return PresetTagRegex().Replace(text, m =>
        {
            string name = m.Groups[1].Value.PyStrip().ToLowerInvariant();
            return Presets.TryGetValue(name, out var body) && ValidateBody(body) ? $"*{body}*" : m.Value;
        });
    }
}
