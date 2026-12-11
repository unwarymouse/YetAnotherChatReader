using System.Text.Json;

namespace Yacr.Core.Twitch;

/// <summary>Global emote codes per service plus a short error summary
/// ("" when every fetch worked).</summary>
public sealed record EmoteFetchResult(
    HashSet<string> Ffz, HashSet<string> Bttv, HashSet<string> SevenTv, string Errors);

/// <summary>Fetches the global emote sets of FrankerFaceZ, BetterTTV and
/// 7TV from their public read-only endpoints.</summary>
public static class EmoteFetcher
{
    public const string FfzUrl = "https://api.frankerfacez.com/v1/set/global";
    public const string BttvUrl = "https://api.betterttv.net/3/cached/emotes/global";
    public const string SevenTvUrl = "https://7tv.io/v3/emote-sets/global";

    // JsonText: an escaped lone surrogate would make GetString() throw,
    // which lost the service's whole emote set.
    private static string? StringProperty(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v)
        && v.ValueKind == JsonValueKind.String
            ? Chat.JsonText.GetString(v)
            : null;

    public static HashSet<string> ParseFfz(string json)
    {
        var codes = new HashSet<string>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("sets", out var sets) || sets.ValueKind != JsonValueKind.Object)
            return codes;
        foreach (var set in sets.EnumerateObject())
        {
            if (set.Value.ValueKind != JsonValueKind.Object
                || !set.Value.TryGetProperty("emoticons", out var emoticons)
                || emoticons.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var emote in emoticons.EnumerateArray())
            {
                if (StringProperty(emote, "name") is { Length: > 0 } name) codes.Add(name);
            }
        }
        return codes;
    }

    public static HashSet<string> ParseBttv(string json)
    {
        var codes = new HashSet<string>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return codes;
        foreach (var emote in doc.RootElement.EnumerateArray())
        {
            if (StringProperty(emote, "code") is { } code) codes.Add(code);
        }
        return codes;
    }

    public static HashSet<string> Parse7Tv(string json)
    {
        var codes = new HashSet<string>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("emotes", out var emotes) || emotes.ValueKind != JsonValueKind.Array)
            return codes;
        foreach (var emote in emotes.EnumerateArray())
        {
            if (StringProperty(emote, "name") is { } name) codes.Add(name);
        }
        return codes;
    }

    /// <summary>Fetch all three services. A failing service contributes
    /// an empty set and an entry in <see cref="EmoteFetchResult.Errors"/>.</summary>
    public static async Task<EmoteFetchResult> FetchAsync(HttpClient http, CancellationToken ct = default)
    {
        var errors = new List<string>();

        async Task<HashSet<string>> One(string name, string url, Func<string, HashSet<string>> parse)
        {
            try
            {
                return parse(await http.GetStringAsync(url, ct).ConfigureAwait(false));
            }
            catch (Exception ex)
            {
                errors.Add($"{name} {ex.GetType().Name}");
                return new HashSet<string>(StringComparer.Ordinal);
            }
        }

        var ffz = await One("FFZ", FfzUrl, ParseFfz).ConfigureAwait(false);
        var bttv = await One("BTTV", BttvUrl, ParseBttv).ConfigureAwait(false);
        var sevenTv = await One("7TV", SevenTvUrl, Parse7Tv).ConfigureAwait(false);
        return new EmoteFetchResult(ffz, bttv, sevenTv, string.Join("; ", errors));
    }
}
