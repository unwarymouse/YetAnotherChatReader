using Xunit;
using Yacr.Core.Settings;

namespace Yacr.Tests;

public class SettingsStoreTests
{
    // The settings file's folder does not exist yet: saving creates it.
    private static string NewPath() =>
        Path.Combine(TestDirs.NewTempDir(), "sub", "settings.json");

    [Fact]
    public void Missing_file_returns_defaults()
    {
        var s = new SettingsStore(NewPath());

        Assert.Equal(100, s.GetInt("speed", 100));
        Assert.True(s.GetBool("flag", true));
        Assert.Equal("x", s.GetStr("name", "x"));
        Assert.Null(s.LoadWarning);
    }

    [Fact]
    public void Values_persist_across_instances()
    {
        var path = NewPath();
        var a = new SettingsStore(path);
        a.SetInt("speed", 150);
        a.SetBool("flag", false);
        a.SetStr("voice_name", "piper:x.onnx");

        var b = new SettingsStore(path);

        Assert.Equal(150, b.GetInt("speed", 100));
        Assert.False(b.GetBool("flag", true));
        Assert.Equal("piper:x.onnx", b.GetStr("voice_name"));
        Assert.Equal(new[] { "flag", "speed", "voice_name" }, b.AllKeys().OrderBy(k => k));
    }

    [Fact]
    public void GetBool_accepts_numbers_and_numeric_strings()
    {
        var path = NewPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{"a":1,"b":0,"c":"1","d":"nope"}""");
        var s = new SettingsStore(path);

        Assert.True(s.GetBool("a", false));
        Assert.False(s.GetBool("b", true));
        Assert.True(s.GetBool("c", false));
        Assert.True(s.GetBool("d", true));   // unparseable -> default
    }

    [Fact]
    public void GetInt_returns_default_for_non_integers()
    {
        var path = NewPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{"a":"12","b":"","c":1.5,"d":[1]}""");
        var s = new SettingsStore(path);

        Assert.Equal(12, s.GetInt("a", 7));
        Assert.Equal(7, s.GetInt("b", 7));
        Assert.Equal(7, s.GetInt("c", 7));
        Assert.Equal(7, s.GetInt("d", 7));
    }

    [Fact]
    public void Json_values_round_trip()
    {
        var path = NewPath();
        new SettingsStore(path).SetJson("chat_blocked_words", new List<string> { "foo", "bar" });

        var words = new SettingsStore(path).GetJson("chat_blocked_words", new List<string>());

        Assert.Equal(new[] { "foo", "bar" }, words);
    }

    [Fact]
    public void GetJson_returns_default_when_shape_is_wrong()
    {
        var path = NewPath();
        var s = new SettingsStore(path);
        s.SetStr("chat_blocked_words", "not a list");

        Assert.Empty(s.GetJson("chat_blocked_words", new List<string>()));
    }

    [Fact]
    public void Corrupt_file_is_moved_aside_and_defaults_load()
    {
        var path = NewPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{ this is not json");

        var s = new SettingsStore(path);

        Assert.NotNull(s.LoadWarning);
        Assert.True(File.Exists(path + ".bad"));
        Assert.Equal(5, s.GetInt("x", 5));
    }

    [Fact]
    public void Remove_and_Contains_work()
    {
        var s = new SettingsStore(NewPath());
        s.SetInt("x", 1);
        Assert.True(s.Contains("x"));

        s.Remove("x");

        Assert.False(s.Contains("x"));
    }
}
