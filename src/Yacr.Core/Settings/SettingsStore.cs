using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Yacr.Core.Text;

namespace Yacr.Core.Settings;

/// <summary>Flat key/value settings persisted to one JSON file. Port of
/// the Python <c>SettingsManager</c>: typed getters never throw and fall
/// back to the supplied default when a value is missing or malformed.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private readonly string _path;
    private readonly object _gate = new();
    private JsonObject _data = new();

    public SettingsStore(string path)
    {
        _path = path;
        Load();
    }

    /// <summary>Set when the file existed but could not be parsed.</summary>
    public string? LoadWarning { get; private set; }

    /// <summary>The file could not be read and could not be moved aside
    /// either: it is not written over until it has been moved.</summary>
    private bool _unreadFileInPlace;

    private string BadPath => _path + ".bad";

    private void Load()
    {
        if (!File.Exists(_path)) return;
        try
        {
            _data = ParseObject(ReadWithRetries())
                    ?? throw new JsonException("root is not a JSON object");
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _data = new JsonObject();
            if (TryMoveAside())
            {
                LoadWarning = $"settings.json was unreadable ({ex.Message}); " +
                              $"moved to {Path.GetFileName(BadPath)} and defaults loaded.";
            }
            else
            {
                // Writing now would replace the user's settings with defaults.
                _unreadFileInPlace = true;
                LoadWarning = $"settings.json was unreadable ({ex.Message}); defaults loaded. " +
                              "It is left as it is, and changes are not saved while it cannot be moved aside.";
            }
        }
    }

    /// <summary>Read the file; another program (antivirus, a sync client)
    /// can hold it for a moment, so a sharing failure is retried.</summary>
    private string ReadWithRetries()
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllText(_path);
            }
            catch (IOException) when (attempt < 3 && File.Exists(_path))
            {
                Thread.Sleep(50);
            }
        }
    }

    private bool TryMoveAside()
    {
        try
        {
            File.Move(_path, BadPath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Parse a JSON object. A repeated key, at any depth, fails
    /// here (as <see cref="JsonException"/>) and not on a later read.</summary>
    private static JsonObject? ParseObject(string json) =>
        JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false })
            as JsonObject;

    /// <summary>Write the file. Best effort: another program (antivirus,
    /// a sync client) can hold it for a moment, so a write is retried and
    /// a failure is logged, never thrown into the caller's work.</summary>
    private void Save()
    {
        if (_unreadFileInPlace)
        {
            if (!TryMoveAside())
            {
                AppLog.Warn("Settings not saved: the unreadable settings.json could not be moved aside.");
                return;
            }
            _unreadFileInPlace = false;
        }
        var tmp = _path + ".tmp";
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                var dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(tmp, _data.ToJsonString(WriteOptions));
                File.Move(tmp, _path, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt < 3)
                {
                    Thread.Sleep(50);
                    continue;
                }
                AppLog.Warn($"Settings could not be saved: {ex.Message}");
                try { File.Delete(tmp); } catch (Exception) { }
                return;
            }
        }
    }

    public bool Contains(string key)
    {
        lock (_gate) return _data.ContainsKey(key);
    }

    public IReadOnlyList<string> AllKeys()
    {
        lock (_gate) return _data.Select(kv => kv.Key).ToList();
    }

    public void Remove(string key)
    {
        lock (_gate)
        {
            if (_data.Remove(key)) Save();
        }
    }

    /// <summary>Python's <c>int(value)</c>: a whole JSON number, true/false,
    /// or a string <c>int()</c> accepts ("1.0", "nan" and "0.5" do not).</summary>
    private static bool TryInteger(JsonNode? node, out BigInteger value)
    {
        value = default;
        if (node is not JsonValue) return false;
        switch (node.GetValueKind())
        {
            case JsonValueKind.Number:
                if (!double.TryParse(node.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                    || !double.IsFinite(d) || d != Math.Floor(d))
                    return false;
                value = new BigInteger(d);
                return true;
            case JsonValueKind.String:
                return PyNumber.TryInt(Yacr.Core.Chat.JsonText.GetString(node), out value);
            case JsonValueKind.True:
                value = BigInteger.One;
                return true;
            case JsonValueKind.False:
                value = BigInteger.Zero;
                return true;
            default:
                return false;
        }
    }

    public int GetInt(string key, int defaultValue)
    {
        lock (_gate)
        {
            if (_data.TryGetPropertyValue(key, out var node) && TryInteger(node, out var n)
                && n >= int.MinValue && n <= int.MaxValue)
                return (int)n;
            return defaultValue;
        }
    }

    /// <summary>Python's <c>bool(int(value))</c>; the default where <c>int()</c> fails.</summary>
    public bool GetBool(string key, bool defaultValue)
    {
        lock (_gate)
        {
            if (_data.TryGetPropertyValue(key, out var node) && TryInteger(node, out var n))
                return !n.IsZero;
            return defaultValue;
        }
    }

    public string GetStr(string key, string defaultValue = "")
    {
        lock (_gate)
        {
            if (!_data.TryGetPropertyValue(key, out var node) || node is null) return defaultValue;
            return node.GetValueKind() == JsonValueKind.String
                ? Yacr.Core.Chat.JsonText.GetString(node)
                : node.ToJsonString();
        }
    }

    public void SetInt(string key, int value) => SetNode(key, JsonValue.Create(value));
    public void SetBool(string key, bool value) => SetNode(key, JsonValue.Create(value));
    public void SetStr(string key, string value) => SetNode(key, JsonValue.Create(value));

    /// <summary>Raw JSON value for <paramref name="key"/> (a private
    /// copy), or null when absent. For shape-tolerant readers.</summary>
    public JsonNode? GetNode(string key)
    {
        lock (_gate)
        {
            return _data.TryGetPropertyValue(key, out var node) ? node?.DeepClone() : null;
        }
    }

    /// <summary>Keys that describe this machine and are never exported or
    /// imported: the window position and the audio device name.</summary>
    public static readonly IReadOnlySet<string> NonPortableKeys =
        new HashSet<string>(StringComparer.Ordinal) { "window_geometry", "audio_device", "twitch_was_connected", "youtube_was_connected" };

    /// <summary>Every portable setting as indented JSON, keys sorted.</summary>
    public string ExportJson()
    {
        lock (_gate)
        {
            var export = new JsonObject();
            foreach (var (key, value) in _data.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (NonPortableKeys.Contains(key) || value is null) continue;
                export[key] = value.DeepClone();
            }
            return export.ToJsonString(WriteOptions);
        }
    }

    /// <summary>Apply the settings in <paramref name="json"/> on top of
    /// the current ones. Keys not in the file are left alone.</summary>
    public void ImportJson(string json)
    {
        if (ParseObject(json) is not JsonObject incoming)
            throw new InvalidDataException("Invalid file: top-level JSON must be an object.");
        lock (_gate)
        {
            foreach (var (key, value) in incoming)
            {
                if (NonPortableKeys.Contains(key)) continue;
                _data[key] = value?.DeepClone();
            }
            Save();
        }
    }

    public T GetJson<T>(string key, T defaultValue)
    {
        lock (_gate)
        {
            if (!_data.TryGetPropertyValue(key, out var node) || node is null) return defaultValue;
            try
            {
                var value = node.Deserialize<T>();
                return value is null ? defaultValue : value;
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
            {
                return defaultValue;
            }
        }
    }

    public void SetJson<T>(string key, T value) => SetNode(key, JsonSerializer.SerializeToNode(value));

    private void SetNode(string key, JsonNode? node)
    {
        lock (_gate)
        {
            _data[key] = node;
            Save();
        }
    }
}
