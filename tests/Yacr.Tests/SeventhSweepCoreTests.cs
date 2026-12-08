using Xunit;
using Yacr.Core.Chat;
using Yacr.Core.Settings;

namespace Yacr.Tests;

/// <summary>Regressions from the seventh bug sweep (Yacr.Core).</summary>
public class SeventhSweepCoreTests
{
    private static string NewPath() => Path.Combine(TestDirs.NewTempDir(), "settings.json");

    // A repeated key inside a nested object (a hand-edited custom voice
    // or mute list) slipped past the load check and threw an
    // ArgumentException on the first read of that setting, at startup.
    [Fact]
    public void A_repeated_key_in_a_nested_setting_falls_back_to_defaults()
    {
        var path = NewPath();
        File.WriteAllText(path, """{"speed": 3, "chat_mutes": {"bob": null, "bob": null}}""");

        var s = new SettingsStore(path);

        Assert.Empty(s.LoadMutes(0));
        Assert.NotNull(s.LoadWarning);
    }

    [Fact]
    public void Importing_a_repeated_key_in_a_nested_setting_is_refused_as_bad_json()
    {
        var s = new SettingsStore(NewPath());

        Assert.ThrowsAny<System.Text.Json.JsonException>(
            () => s.ImportJson("""{"chat_mutes": {"bob": null, "bob": null}}"""));
        Assert.Empty(s.LoadMutes(0));
    }

    // The stricter load check must still accept the release's starting settings.
    [Fact]
    public void The_shipped_starting_settings_load_without_a_warning()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "settings.default.json"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var path = NewPath();
        File.Copy(Path.Combine(dir!.FullName, "settings.default.json"), path);

        var s = new SettingsStore(path);

        Assert.Null(s.LoadWarning);
        Assert.True(s.GetBool("chat_soundbites_enabled", false));
        Assert.Empty(s.LoadSoundbites());   // no sound bites ship with the app
        Assert.Equal("sapi:Microsoft Zira Desktop", s.GetStr("voice_name"));
        Assert.True(s.GetBool("show_sapi_voices", false));
    }

    // A settings file another program held open while the app started
    // could be neither read nor moved aside; the first change then wrote
    // the defaults over it and every setting was lost.
    [Fact]
    public void A_settings_file_that_is_locked_at_startup_is_not_overwritten()
    {
        var path = NewPath();
        const string original = """{"speed": 3}""";
        File.WriteAllText(path, original);

        SettingsStore s;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            s = new SettingsStore(path);
        s.SetBool("other", true);

        bool kept = File.ReadAllText(path).Contains("\"speed\"")
                    || (File.Exists(path + ".bad") && File.ReadAllText(path + ".bad") == original);
        Assert.True(kept);
        Assert.NotNull(s.LoadWarning);
    }
}
