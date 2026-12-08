using System.Text.Json;
using Xunit;
using Yacr.Core.InlineTags;
using Yacr.Core.Text;

namespace Yacr.Tests;

public class TagGoldenTests
{
    private static readonly JsonElement Golden = Load();

    private static JsonElement Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "tags_golden.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.Clone();
    }

    internal static JsonElement Section(string name) => Golden.GetProperty(name);

    private static object?[] PartJson(TagPart part) => part switch
    {
        SoundPart s => new object?[] { "sound", s.Name },
        DirectivePart d => new object?[] { "directive", d.Name, d.Value },
        ClosePart c => new object?[] { "close", c.Name },
        _ => throw new InvalidOperationException(),
    };

    private static object?[] SegmentJson(Segment segment) => segment switch
    {
        TextSegment t => new object?[] { "text", t.Text },
        TagSegment t => PartJson(t.Part),
        CompoundSegment c => new object?[] { "compound", c.Parts.Select(PartJson).ToArray() },
        _ => throw new InvalidOperationException(),
    };

    internal static (string Type, object? Value)? ActionJson(DirectiveAction? action) => action switch
    {
        null => null,
        DelayAction a => ("delay", a.Seconds),
        SetVoiceAction a => ("set_voice", a.Name),
        SetSpeedAction a => ("set_speed", a.Preset),
        SetVolumeAction a => ("set_volume", a.Fraction),
        SetPanAction a => ("set_pan", a.Pan),
        SetWaitAction a => ("set_wait", a.Seconds),
        SetMusicAction a => ("set_music", a.Name),
        SetMusicVolumeAction a => ("set_music_volume", a.Volume),
        SetMusicPanAction a => ("set_music_pan", a.Pan),
        MusicPauseAction a => ("music_pause", a.Seconds),
        SetMusicSpeedAction a => ("set_music_speed", a.Multiplier),
        SetMusicPitchAction a => ("set_music_pitch", a.Multiplier),
        SetMusicDspAction a => ("set_music_dsp", a.Effect),
        MusicFadeoutAction a => ("music_fadeout", a.Seconds),
        MusicFadeinConfigAction a => ("music_fadein_config", a.Seconds),
        SetEffectAction a => ("set_effect", a.Name),
        _ => throw new InvalidOperationException(),
    };

    /// <summary>Normalize JSON text so Python's and .NET's output compare equal.</summary>
    private static string Canonical(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return JsonSerializer.Serialize(doc.RootElement);
    }

    [Fact]
    public void SplitMessage_matches_python()
    {
        var failures = new List<string>();
        foreach (var c in Section("split").EnumerateArray())
        {
            string text = c[0].GetString()!;
            int maxTags = c[1].GetInt32();
            string expected = Canonical(c[2].GetRawText());
            string actual = JsonSerializer.Serialize(TagParser.SplitMessage(text, maxTags).Select(SegmentJson));
            if (actual != expected)
                failures.Add($"{GoldenData.Show(text)} max={maxTags}\n  got      {actual}\n  expected {expected}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void Dispatch_matches_python()
    {
        var failures = new List<string>();
        foreach (var c in Section("dispatch").EnumerateArray())
        {
            string name = c[0].GetString()!;
            string value = c[1].GetString()!;
            var action = ActionJson(Directives.Dispatch(name, value));
            string actual = action is null
                ? "null"
                : JsonSerializer.Serialize(new object?[] { action.Value.Type, action.Value.Value });
            // Python writes 1.0 where .NET writes 1; compare as parsed numbers.
            if (!JsonEqual(actual, c[2].GetRawText()))
                failures.Add($"{name}:{GoldenData.Show(value)} => {actual}, expected {c[2].GetRawText()}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    private static bool JsonEqual(string a, string b)
    {
        using var da = JsonDocument.Parse(a);
        using var db = JsonDocument.Parse(b);
        return ElementEqual(da.RootElement, db.RootElement);
    }

    private static bool ElementEqual(JsonElement a, JsonElement b)
    {
        if (a.ValueKind == JsonValueKind.Number && b.ValueKind == JsonValueKind.Number)
            return Math.Abs(a.GetDouble() - b.GetDouble()) < 1e-12;
        if (a.ValueKind != b.ValueKind) return false;
        if (a.ValueKind == JsonValueKind.Array)
        {
            if (a.GetArrayLength() != b.GetArrayLength()) return false;
            for (int i = 0; i < a.GetArrayLength(); i++)
            {
                if (!ElementEqual(a[i], b[i])) return false;
            }
            return true;
        }
        return a.ValueKind != JsonValueKind.String || a.GetString() == b.GetString();
    }

    [Fact]
    public void Effect_catalog_matches_python()
    {
        var expected = Section("effects").EnumerateArray()
            .Select(e => (e[0].GetString()!, e[1].GetString()!, e[2].GetString()!)).ToList();
        var actual = EffectCatalog.Effects.Select(e => (e.Name, e.ParamName, e.ParamValue)).ToList();
        Assert.Equal(expected, actual);

        static string[] Names(JsonElement e) => e.EnumerateArray().Select(x => x.GetString()!).ToArray();
        Assert.Equal(Names(Section("bare_effect_names")), EffectCatalog.BareNames.OrderBy(x => x, StringComparer.Ordinal));
        Assert.Equal(Names(Section("effect_close_names")), EffectCatalog.CloseNames.OrderBy(x => x, StringComparer.Ordinal));
        Assert.Equal(Names(Section("reserved_bare_directives")),
            EffectCatalog.ReservedBareDirectives.OrderBy(x => x, StringComparer.Ordinal));
        foreach (var param in Section("param_effect_lookup").EnumerateObject())
        {
            foreach (var entry in param.Value.EnumerateObject())
                Assert.Equal(entry.Value.GetString(), EffectCatalog.ParamLookup[param.Name][entry.Name]);
        }
    }

    [Theory]
    [InlineData("1.5", 1.5)]
    [InlineData(" 2 ", 2.0)]
    [InlineData("1e1", 10.0)]
    [InlineData("1_0", 10.0)]
    [InlineData(".5", 0.5)]
    [InlineData("5.", 5.0)]
    [InlineData("+2", 2.0)]
    [InlineData("-0.25", -0.25)]
    [InlineData("1_000.5e-1", 100.05)]
    public void TryFloat_accepts_what_python_float_accepts(string text, double expected)
    {
        Assert.True(PyNumber.TryFloat(text, out var value));
        Assert.Equal(expected, value, 12);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1__0")]
    [InlineData("_1")]
    [InlineData("1_")]
    [InlineData("1,5")]
    [InlineData("0x10")]
    [InlineData(".")]
    [InlineData("e5")]
    [InlineData("1 2")]
    [InlineData(null)]
    public void TryFloat_rejects_what_python_float_rejects(string? text)
    {
        Assert.False(PyNumber.TryFloat(text, out _));
    }

    [Fact]
    public void TryFloat_handles_infinity_and_nan_words()
    {
        Assert.True(PyNumber.TryFloat("inf", out var inf) && double.IsPositiveInfinity(inf));
        Assert.True(PyNumber.TryFloat("-Infinity", out var ninf) && double.IsNegativeInfinity(ninf));
        Assert.True(PyNumber.TryFloat("NaN", out var nan) && double.IsNaN(nan));
    }

    [Fact]
    public void Round_min_max_follow_python()
    {
        Assert.Equal(150, PyNumber.Round(150.5));
        Assert.Equal(152, PyNumber.Round(151.5));
        Assert.Equal(2, PyNumber.Round(2.5));
        Assert.Equal(-2, PyNumber.Round(-2.5));
        Assert.Equal(0.1, PyNumber.Max(0.1, double.NaN));     // comparison false -> first argument
        Assert.True(double.IsNaN(PyNumber.Max(double.NaN, 0.1)));
        Assert.Equal(2.0, PyNumber.Min(2.0, double.NaN));
        Assert.Equal(3, PyNumber.Max(1, 3));
        Assert.Equal(1, PyNumber.Min(1, 3));
    }
}
