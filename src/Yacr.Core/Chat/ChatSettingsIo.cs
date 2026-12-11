using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Yacr.Core.Settings;
using Yacr.Core.Soundbites;
using Yacr.Core.Text;

namespace Yacr.Core.Chat;

/// <summary>A chatter's own voice. <see cref="VoiceName"/> is a
/// <c>kind:id</c> voice id; speed is the 50-200 slider value, volume 1-200
/// (the editor's range; chatters' own !setvoice stops at 100).</summary>
public sealed record CustomVoice(string VoiceName, int Speed, int Volume);

/// <summary>Reads JSON strings that System.Text.Json refuses to turn
/// into .NET strings. An escaped lone surrogate (<c>"\ud83d"</c> with no
/// partner) is valid JSON, and Python reads it, but
/// <see cref="JsonElement.GetString"/> throws InvalidOperationException
/// on it, which is not the JsonException callers expect from bad input.</summary>
internal static class JsonText
{
    /// <summary>The string value of <paramref name="element"/> (which must
    /// be a JSON string), with any lone surrogate replaced by U+FFFD, as
    /// a UTF-8 decoder and the settings writer both do.</summary>
    public static string GetString(JsonElement element)
    {
        try
        {
            return element.GetString() ?? "";
        }
        catch (InvalidOperationException) when (element.ValueKind == JsonValueKind.String)
        {
            return Unescape(element.GetRawText());
        }
    }

    /// <summary>The string value of a <see cref="JsonValue"/> holding a string.</summary>
    public static string GetString(JsonNode node)
    {
        try
        {
            return node.GetValue<string>();
        }
        catch (InvalidOperationException) when (node is JsonValue value && value.TryGetValue(out JsonElement element))
        {
            return GetString(element);
        }
    }

    /// <summary>Decode an already-validated JSON string token (quotes included).</summary>
    private static string Unescape(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        for (int i = 1; i < raw.Length - 1; i++)
        {
            char c = raw[i];
            if (c != '\\')
            {
                sb.Append(c);
                continue;
            }
            char e = raw[++i];
            switch (e)
            {
                case 'b': sb.Append('\b'); break;
                case 'f': sb.Append('\f'); break;
                case 'n': sb.Append('\n'); break;
                case 'r': sb.Append('\r'); break;
                case 't': sb.Append('\t'); break;
                case 'u':
                    sb.Append((char)int.Parse(raw.AsSpan(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                    i += 4;
                    break;
                default: sb.Append(e); break;   // \" \\ \/
            }
        }
        for (int i = 0; i < sb.Length; i++)
        {
            if (char.IsHighSurrogate(sb[i]) && i + 1 < sb.Length && char.IsLowSurrogate(sb[i + 1])) i++;
            else if (char.IsSurrogate(sb[i])) sb[i] = '�';
        }
        return sb.ToString();
    }
}

/// <summary>Typed readers/writers for the chat lists kept in settings.
/// Readers drop malformed entries instead of failing, so a partly
/// damaged settings file still opens.</summary>
public static class ChatSettingsIo
{
    private static string? AsString(JsonNode? node) =>
        node is JsonValue && node.GetValueKind() == JsonValueKind.String ? JsonText.GetString(node) : null;

    /// <summary>Python's <c>int(x)</c> for a JSON number (truncated), a
    /// string <c>int()</c> accepts ("1.0" is not one) or true/false.</summary>
    private static int AsInt(JsonNode? node, int fallback)
    {
        if (node is not JsonValue) return fallback;
        switch (node.GetValueKind())
        {
            case JsonValueKind.Number:
                if (double.TryParse(node.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                    && d is >= int.MinValue and <= int.MaxValue)
                    return (int)d;
                return fallback;
            case JsonValueKind.String:
                return PyNumber.TryInt(JsonText.GetString(node), out var n) && n >= int.MinValue && n <= int.MaxValue
                    ? (int)n
                    : fallback;
            case JsonValueKind.True:
                return 1;
            case JsonValueKind.False:
                return 0;
            default:
                return fallback;
        }
    }

    public static List<string> LoadStringList(this SettingsStore settings, string key)
    {
        var list = new List<string>();
        if (settings.GetNode(key) is JsonArray array)
        {
            foreach (var item in array)
            {
                if (AsString(item) is { } s) list.Add(s);
            }
        }
        return list;
    }

    public static void SaveStringList(this SettingsStore settings, string key, IEnumerable<string> values) =>
        settings.SetJson(key, values.ToList());

    /// <summary>A list of two-string pairs, e.g. replacements.
    /// <paramref name="requireNonEmpty"/> also drops pairs with an empty side.</summary>
    public static List<(string, string)> LoadPairs(this SettingsStore settings, string key,
        bool requireNonEmpty = false)
    {
        var list = new List<(string, string)>();
        if (settings.GetNode(key) is JsonArray array)
        {
            foreach (var item in array)
            {
                if (item is JsonArray { Count: 2 } pair && AsString(pair[0]) is { } a && AsString(pair[1]) is { } b)
                {
                    if (requireNonEmpty && (a.Length == 0 || b.Length == 0)) continue;
                    list.Add((a, b));
                }
            }
        }
        return list;
    }

    public static void SavePairs(this SettingsStore settings, string key, IEnumerable<(string, string)> pairs) =>
        settings.SetJson(key, pairs.Select(p => new[] { p.Item1, p.Item2 }).ToList());

    /// <summary>nick (lowercase) -> voice. A voice name without a
    /// <c>kind:</c> prefix is treated as a Piper file.</summary>
    public static Dictionary<string, CustomVoice> LoadCustomVoices(this SettingsStore settings)
    {
        var result = new Dictionary<string, CustomVoice>(StringComparer.Ordinal);
        if (settings.GetNode("chat_custom_voices") is JsonObject obj)
        {
            foreach (var (nick, value) in obj)
            {
                if (value is not JsonObject entry || !entry.ContainsKey("voice_name")) continue;
                string voiceName = AsString(entry["voice_name"]) ?? entry["voice_name"]?.ToJsonString() ?? "";
                if (voiceName.Length > 0 && !voiceName.Contains(':')) voiceName = "piper:" + voiceName;
                // Kept to the ranges the editor and !setvoice allow.
                result[nick.ToLowerInvariant()] = new CustomVoice(voiceName,
                    Math.Clamp(AsInt(entry["speed"], 100), 50, 200),
                    Math.Clamp(AsInt(entry["volume"], 100), 1, 200));
            }
        }
        return result;
    }

    public static void SaveCustomVoices(this SettingsStore settings, IReadOnlyDictionary<string, CustomVoice> voices)
    {
        var obj = new JsonObject();
        foreach (var (nick, v) in voices)
        {
            obj[nick] = new JsonObject
            {
                ["voice_name"] = v.VoiceName,
                ["speed"] = v.Speed,
                ["volume"] = v.Volume,
            };
        }
        settings.SetJson("chat_custom_voices", obj);
    }

    /// <summary>nick (lowercase) -> expiry as unix seconds, or null for a
    /// permanent mute. Entries already expired at <paramref name="now"/>
    /// are dropped.</summary>
    public static Dictionary<string, double?> LoadMutes(this SettingsStore settings, double now)
    {
        var result = new Dictionary<string, double?>(StringComparer.Ordinal);
        if (settings.GetNode("chat_mutes") is JsonObject obj)
        {
            foreach (var (nick, value) in obj)
            {
                string key = nick.ToLowerInvariant();
                if (value is null)
                {
                    result[key] = null;
                    continue;
                }
                string raw = value.GetValueKind() switch
                {
                    JsonValueKind.Number => value.ToJsonString(),
                    JsonValueKind.String => JsonText.GetString(value),
                    _ => "",
                };
                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var expiry)
                    && expiry > now)
                    // An endless expiry (1e999) cannot be written back: it is permanent.
                    result[key] = double.IsFinite(expiry) ? expiry : null;
            }
        }
        return result;
    }

    public static void SaveMutes(this SettingsStore settings, IReadOnlyDictionary<string, double?> mutes)
    {
        var obj = new JsonObject();
        foreach (var (nick, expiry) in mutes) obj[nick] = expiry is { } e ? JsonValue.Create(e) : null;
        settings.SetJson("chat_mutes", obj);
    }

    /// <summary>Highest soundbite weight (the editor's limit too).</summary>
    public const int MaxSoundbiteWeight = 100;

    /// <summary>Soundbite entries: [name, file] or [name, file, weight].</summary>
    public static List<SoundbiteEntry> LoadSoundbites(this SettingsStore settings)
    {
        var list = new List<SoundbiteEntry>();
        if (settings.GetNode("chat_soundbites") is JsonArray array)
        {
            foreach (var item in array)
            {
                if (item is not JsonArray { Count: >= 2 } entry) continue;
                if (AsString(entry[0]) is not { Length: > 0 } name) continue;
                if (AsString(entry[1]) is not { Length: > 0 } file) continue;
                int weight = entry.Count >= 3 ? Math.Clamp(AsInt(entry[2], 1), 1, MaxSoundbiteWeight) : 1;
                list.Add(new SoundbiteEntry(name, file, weight));
            }
        }
        return list;
    }

    public static void SaveSoundbites(this SettingsStore settings, IEnumerable<SoundbiteEntry> entries)
    {
        var array = new JsonArray();
        foreach (var e in entries) array.Add(new JsonArray(e.Name, e.FileName, e.Weight));
        settings.SetJson("chat_soundbites", array);
    }

    /// <summary>A name -> text map (presets, music). Keys are lower-cased;
    /// entries with an empty key or value are dropped.</summary>
    public static Dictionary<string, string> LoadStringMap(this SettingsStore settings, string key)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (settings.GetNode(key) is JsonObject obj)
        {
            foreach (var (name, value) in obj)
            {
                if (name.Length > 0 && AsString(value) is { Length: > 0 } text)
                    map[name.ToLowerInvariant()] = text;
            }
        }
        return map;
    }

    public static void SaveStringMap(this SettingsStore settings, string key,
        IReadOnlyDictionary<string, string> map)
    {
        var obj = new JsonObject();
        foreach (var (name, value) in map) obj[name.ToLowerInvariant()] = value;
        settings.SetJson(key, obj);
    }

    /// <summary>Intro stingers: [nick, "soundbite" | "tts", content].</summary>
    public static List<IntroStinger> LoadIntroStingers(this SettingsStore settings)
    {
        var list = new List<IntroStinger>();
        if (settings.GetNode("chat_intro_stingers") is JsonArray array)
        {
            foreach (var item in array)
            {
                if (item is JsonArray { Count: 3 } entry
                    && AsString(entry[0]) is { Length: > 0 } nick
                    && AsString(entry[1]) is { } kind
                    && (kind == IntroStingersController.KindSoundbite || kind == IntroStingersController.KindTts)
                    && AsString(entry[2]) is { Length: > 0 } content)
                    list.Add(new IntroStinger(nick, kind, content));
            }
        }
        return list;
    }

    public static void SaveIntroStingers(this SettingsStore settings, IEnumerable<IntroStinger> entries)
    {
        var array = new JsonArray();
        foreach (var e in entries) array.Add(new JsonArray(e.Nick, e.Kind, e.Content));
        settings.SetJson("chat_intro_stingers", array);
    }
}
