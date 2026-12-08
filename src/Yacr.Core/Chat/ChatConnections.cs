using Yacr.Core.Settings;

namespace Yacr.Core.Chat;

/// <summary>Which chat connections (Twitch, YouTube) the Chat tab shows.
/// A connection that is not added stays out of the way.</summary>
public static class ChatConnections
{
    public const string SettingsKey = "chat_connections";
    public const string Twitch = "twitch";
    public const string YouTube = "youtube";

    /// <summary>Every connection kind, in display order.</summary>
    public static IReadOnlyList<string> All { get; } = new[] { Twitch, YouTube };

    public static string DisplayName(string id) => id == YouTube ? "YouTube" : "Twitch";

    /// <summary>The added connections in display order. Before the user
    /// has chosen, a used channel decides; a fresh install shows Twitch.</summary>
    public static List<string> Load(SettingsStore settings)
    {
        if (settings.Contains(SettingsKey))
        {
            var saved = new HashSet<string>(settings.LoadStringList(SettingsKey), StringComparer.OrdinalIgnoreCase);
            return All.Where(saved.Contains).ToList();
        }
        bool twitch = settings.GetStr("twitch_channel", "").Trim().Length > 0;
        bool youTube = settings.GetStr("youtube_channel", "").Trim().Length > 0;
        var result = new List<string>();
        if (twitch || !youTube) result.Add(Twitch);
        if (youTube) result.Add(YouTube);
        return result;
    }

    public static void Save(SettingsStore settings, IEnumerable<string> ids)
    {
        var set = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
        settings.SaveStringList(SettingsKey, All.Where(set.Contains));
    }
}
