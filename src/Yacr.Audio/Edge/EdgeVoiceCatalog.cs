using System.Globalization;
using System.Text.Json;

namespace Yacr.Audio.Edge;

/// <summary>One online voice. <paramref name="LocaleName"/> is the
/// readable name of its locale, e.g. "English (United States)".</summary>
public sealed record EdgeVoice(string ShortName, string Locale, string Gender, string LocaleName)
{
    public string Label => $"[Edge] {ShortName}  ({Locale}, {Gender})";
}

/// <summary>A locale in the voice list and how many voices it has.</summary>
public sealed record EdgeLocale(string Locale, string Name, int Count);

/// <summary>The Edge voice list: parsing the service's JSON, and
/// choosing which locales to show.</summary>
public static class EdgeVoiceCatalog
{
    /// <summary>Voices in the order the service lists them. Entries
    /// without a usable name are left out; anything that is not a voice
    /// list gives an empty result.</summary>
    public static List<EdgeVoice> Parse(string json)
    {
        var voices = new List<EdgeVoice>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return voices;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                string shortName = Text(item, "ShortName");
                if (shortName.Length == 0 || EdgeProtocol.ServerVoiceName(shortName) is null) continue;
                string locale = Text(item, "Locale");
                voices.Add(new EdgeVoice(shortName, locale, Text(item, "Gender"),
                    LocaleName(Text(item, "FriendlyName"), locale)));
            }
        }
        catch (JsonException)
        {
            voices.Clear();
        }
        return voices;
    }

    private static string Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    /// <summary>"Microsoft Ava Online (Natural) - English (United States)"
    /// names its locale after the dash; failing that, ask Windows.</summary>
    private static string LocaleName(string friendlyName, string locale)
    {
        int dash = friendlyName.LastIndexOf(" - ", StringComparison.Ordinal);
        if (dash >= 0 && dash + 3 < friendlyName.Length) return friendlyName[(dash + 3)..].Trim();
        try
        {
            var culture = CultureInfo.GetCultureInfo(locale, predefinedOnly: true);
            return culture.EnglishName;
        }
        catch (CultureNotFoundException)
        {
            return locale;
        }
    }

    /// <summary>Every locale that has voices, sorted by its readable name.</summary>
    public static List<EdgeLocale> Locales(IEnumerable<EdgeVoice> voices) =>
        voices.GroupBy(v => v.Locale, StringComparer.OrdinalIgnoreCase)
            .Select(g => new EdgeLocale(g.First().Locale, g.First().LocaleName, g.Count()))
            .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(l => l.Locale, StringComparer.Ordinal)
            .ToList();

    /// <summary>What to show before the user has chosen: the system
    /// locale; else every locale of the system language; else
    /// <c>en-US</c>; else everything.</summary>
    public static List<string> DefaultLocales(IEnumerable<string> available, string cultureName)
    {
        var all = available.ToList();
        var exact = all.Where(l => string.Equals(l, cultureName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count > 0) return exact;

        string language = cultureName.Split('-')[0];
        if (language.Length > 0)
        {
            var sameLanguage = all.Where(l =>
                string.Equals(l.Split('-')[0], language, StringComparison.OrdinalIgnoreCase)).ToList();
            if (sameLanguage.Count > 0) return sameLanguage;
        }

        var english = all.Where(l => string.Equals(l, "en-US", StringComparison.OrdinalIgnoreCase)).ToList();
        return english.Count > 0 ? english : all;
    }
}
