namespace Yacr.Core;

/// <summary>Locations of the user-facing folders and the settings file.
/// The app root is the directory that holds <c>voices/</c>.</summary>
public sealed class AppPaths
{
    public AppPaths(string root) => Root = Path.GetFullPath(root);

    public string Root { get; }
    public string VoicesDir => Path.Combine(Root, "voices");
    public string SoundbitesDir => Path.Combine(Root, "soundbites");
    public string MusicDir => Path.Combine(Root, "music");
    public string SettingsFile => Path.Combine(Root, "settings.json");

    /// <summary>Starting settings for a fresh install, copied to
    /// <see cref="SettingsFile"/> when that does not exist yet.</summary>
    public string DefaultSettingsFile => Path.Combine(Root, "settings.default.json");

    /// <summary>The last Edge voice list fetched, so the app can list
    /// those voices at once (and offline) on the next start.</summary>
    public string EdgeVoiceCacheFile => Path.Combine(Root, "edge_voices.json");

    /// <summary>Walk up from <paramref name="startDir"/> looking for a
    /// directory that contains <c>voices</c>. Debug builds run from
    /// <c>src/Yacr.App/bin/...</c> and must find the repo-root folders;
    /// a published build finds them beside the exe. Falls back to
    /// <paramref name="startDir"/> itself.</summary>
    public static AppPaths Find(string startDir, int maxLevels = 8)
    {
        var start = Path.GetFullPath(startDir);
        var dir = new DirectoryInfo(start);
        for (int i = 0; dir != null && i <= maxLevels; i++, dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "voices")))
                return new AppPaths(dir.FullName);
        }
        return new AppPaths(start);
    }

    public void EnsureFolders()
    {
        Directory.CreateDirectory(VoicesDir);
        Directory.CreateDirectory(SoundbitesDir);
        Directory.CreateDirectory(MusicDir);
    }
}
