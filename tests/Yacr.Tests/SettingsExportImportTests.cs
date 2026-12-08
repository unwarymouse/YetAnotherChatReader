using System.Text.Json;
using Xunit;
using Yacr.Core.Chat;
using Yacr.Core.Settings;

namespace Yacr.Tests;

public class SettingsExportImportTests
{
    private static SettingsStore NewSettings() =>
        new(Path.Combine(TestDirs.NewTempDir(), "settings.json"));

    [Fact]
    public void Export_contains_everything_except_machine_specific_keys()
    {
        var s = NewSettings();
        s.SetInt("speed", 140);
        s.SetBool("chat_skip_urls", false);
        s.SetStr("window_geometry", "1,2,3,4,0");
        s.SetStr("audio_device", "Speakers");
        s.SaveStringList("chat_blocked_words", new[] { "banana" });

        using var doc = JsonDocument.Parse(s.ExportJson());

        var keys = doc.RootElement.EnumerateObject().Select(p => p.Name).ToList();
        Assert.Equal(new[] { "chat_blocked_words", "chat_skip_urls", "speed" }, keys);   // sorted
        Assert.Equal(140, doc.RootElement.GetProperty("speed").GetInt32());
        Assert.Equal("banana", doc.RootElement.GetProperty("chat_blocked_words")[0].GetString());
    }

    [Fact]
    public void Import_applies_values_keeps_unlisted_keys_and_skips_machine_specific_ones()
    {
        var source = NewSettings();
        source.SetInt("speed", 140);
        source.SavePairs("chat_replacements", new[] { ("cool", "lame") });
        string exported = source.ExportJson();

        var target = NewSettings();
        target.SetInt("volume", 55);
        target.SetStr("audio_device", "Headset");
        target.ImportJson(exported.Replace("{", "{ \"audio_device\": \"Other\", \"window_geometry\": \"9,9,9,9,1\",", StringComparison.Ordinal));

        Assert.Equal(140, target.GetInt("speed", 100));
        Assert.Equal(55, target.GetInt("volume", 100));                 // not in the file: kept
        Assert.Equal("Headset", target.GetStr("audio_device"));          // never imported
        Assert.False(target.Contains("window_geometry"));
        Assert.Equal(("cool", "lame"), Assert.Single(new ChatFilterPipeline(target).Replacements));
    }

    [Theory]
    [InlineData("[1, 2, 3]")]
    [InlineData("\"text\"")]
    public void Import_rejects_json_that_is_not_an_object(string json)
    {
        Assert.Throws<InvalidDataException>(() => NewSettings().ImportJson(json));
    }

    [Fact]
    public void Import_of_broken_json_throws_and_changes_nothing()
    {
        var s = NewSettings();
        s.SetInt("speed", 140);

        Assert.ThrowsAny<JsonException>(() => s.ImportJson("{ not json"));
        Assert.Equal(140, s.GetInt("speed", 100));
    }
}
