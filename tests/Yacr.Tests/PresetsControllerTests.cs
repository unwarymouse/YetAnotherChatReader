using Xunit;
using Yacr.Core.InlineTags;
using Yacr.Core.Settings;

namespace Yacr.Tests;

public class PresetsControllerTests
{
    private static SettingsStore NewSettings() =>
        new(Path.Combine(TestDirs.NewTempDir(), "settings.json"));

    private static PresetsController FromGolden()
    {
        var settings = NewSettings();
        var map = TagGoldenTests.Section("presets").GetProperty("map").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.GetString()!);
        settings.SetJson("chat_inline_presets", map);
        return new PresetsController(settings);
    }

    [Fact]
    public void ExpandInText_matches_python()
    {
        var presets = FromGolden();
        foreach (var c in TagGoldenTests.Section("presets").GetProperty("expand").EnumerateArray())
            Assert.Equal(c[1].GetString(), presets.ExpandInText(c[0].GetString()!));
    }

    [Fact]
    public void Validation_matches_python()
    {
        var golden = TagGoldenTests.Section("presets");
        foreach (var c in golden.GetProperty("valid_names").EnumerateArray())
            Assert.True(c[1].GetBoolean() == PresetsController.ValidateName(c[0].GetString()), c[0].GetString());
        foreach (var c in golden.GetProperty("valid_bodies").EnumerateArray())
            Assert.True(c[1].GetBoolean() == PresetsController.ValidateBody(c[0].GetString()), c[0].GetString());
    }

    [Fact]
    public void Add_update_rename_remove_persist()
    {
        var settings = NewSettings();
        var presets = new PresetsController(settings);

        Assert.True(presets.Add("Hype", "voice:announcer,fast"));
        Assert.False(presets.Add("hype", "dup"));              // case-insensitive duplicate
        Assert.False(presets.Add("bad name", "x"));
        Assert.False(presets.Add("ok", "has*star"));
        Assert.True(presets.Update("HYPE", "megaphone"));
        Assert.False(presets.Update("missing", "x"));
        Assert.True(presets.Add("other", "echo"));
        Assert.False(presets.Rename("hype", "other", "x"));    // target exists
        Assert.True(presets.Rename("hype", "Loud", "megaphone,fast"));
        Assert.Null(presets.Get("hype"));
        Assert.Equal("megaphone,fast", presets.Get("LOUD"));
        Assert.True(presets.Remove("other"));
        Assert.False(presets.Remove("other"));

        var reloaded = new PresetsController(settings);
        Assert.Equal(new[] { new KeyValuePair<string, string>("loud", "megaphone,fast") }, reloaded.SortedItems());
    }
}
