using System.Text.Json;
using Xunit;
using Yacr.Core.Chat;
using Yacr.Core.Settings;
using Yacr.Core.Soundbites;
using Yacr.Core.Text;
using Yacr.Core.Voices;

namespace Yacr.Tests;

public class CommandsGoldenTests
{
    internal static readonly JsonElement Golden = Load();

    private static JsonElement Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "commands_golden.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.Clone();
    }

    [Fact]
    public void ParseSetVoiceArgs_matches_python()
    {
        foreach (var c in Golden.GetProperty("parse").EnumerateArray())
        {
            string arg = c[0].GetString()!;
            var (name, speed, volume) = ChatCommandHandler.ParseSetVoiceArgs(arg);

            Assert.True(name == c[1][0].GetString(), $"name for {GoldenData.Show(arg)}: {name}");
            int? wantSpeed = c[1][1].ValueKind == JsonValueKind.Null ? null : c[1][1].GetInt32();
            int? wantVolume = c[1][2].ValueKind == JsonValueKind.Null ? null : c[1][2].GetInt32();
            Assert.True(speed == wantSpeed, $"speed for {GoldenData.Show(arg)}: {speed}");
            Assert.True(volume == wantVolume, $"volume for {GoldenData.Show(arg)}: {volume}");
        }
    }

    [Fact]
    public void Template_formatting_matches_python()
    {
        foreach (var c in Golden.GetProperty("templates").EnumerateArray())
            Assert.Equal(c[2].GetString(), IntroStingersController.FormatTtsTemplate(c[0].GetString(), c[1].GetString()!));
    }

    [Theory]
    [InlineData("name", "'name'")]
    [InlineData("it's", "\"it's\"")]
    [InlineData("say \"hi\"", "'say \"hi\"'")]
    [InlineData("both ' and \"", "'both \\' and \"'")]
    [InlineData("back\\slash", "'back\\\\slash'")]
    [InlineData("", "''")]
    public void Repr_quotes_like_python(string value, string expected)
    {
        Assert.Equal(expected, PyText.Repr(value));
    }

    [Fact]
    public void Every_command_behaves_as_in_python()
    {
        var failures = new List<string>();
        var voiceList = Golden.GetProperty("voices").EnumerateArray()
            .Select(v => new VoiceInfo(v.GetProperty("kind").GetString()!, v.GetProperty("id").GetString()!,
                v.GetProperty("label").GetString()!))
            .ToList();
        var soundDir = TestDirs.NewTempDir();
        foreach (var file in Golden.GetProperty("sound_files").EnumerateArray())
            File.WriteAllText(Path.Combine(soundDir, file.GetString()!), "x");

        foreach (var scenario in Golden.GetProperty("scenarios").EnumerateArray())
        {
            string name = scenario.GetProperty("name").GetString()!;
            var cfg = scenario.GetProperty("cfg");
            var settings = new SettingsStore(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
            if (cfg.TryGetProperty("bools", out var bools))
            {
                foreach (var b in bools.EnumerateObject()) settings.SetBool(b.Name, b.Value.GetBoolean());
            }
            if (cfg.TryGetProperty("ints", out var ints))
            {
                foreach (var n in ints.EnumerateObject()) settings.SetInt(n.Name, n.Value.GetInt32());
            }
            if (cfg.TryGetProperty("soundbites", out var bites))
            {
                settings.SaveSoundbites(bites.EnumerateArray().Select(e =>
                    new SoundbiteEntry(e[0].GetString()!, e[1].GetString()!, e[2].GetInt32())));
            }
            foreach (var (key, prop) in new[] { ("chat_soundbite_aliases", "aliases"), ("chat_voice_pool", "voice_pool") })
            {
                if (cfg.TryGetProperty(prop, out var list))
                    settings.SavePairs(key, list.EnumerateArray().Select(p => (p[0].GetString()!, p[1].GetString()!)));
            }
            if (cfg.TryGetProperty("custom_voices", out var custom))
            {
                settings.SaveCustomVoices(custom.EnumerateObject().ToDictionary(p => p.Name, p => new CustomVoice(
                    p.Value.GetProperty("voice_name").GetString()!, p.Value.GetProperty("speed").GetInt32(),
                    p.Value.GetProperty("volume").GetInt32())));
            }

            var engines = voiceList.GroupBy(v => v.Kind).Select(g =>
            {
                var engine = new FakeEngine(g.Key, $"[{g.Key}]");
                engine.VoicesToReturn.AddRange(g);
                return (ITtsEngine)engine;
            }).ToList();
            var voices = new VoiceController(settings, engines, "voices");
            voices.Refresh();
            var filter = new ChatFilterPipeline(settings);
            var status = new List<string>();
            var plays = new List<string>();
            int refreshes = 0;
            var handler = new ChatCommandHandler(filter, voices, new SoundbitesController(settings, soundDir))
            {
                OnStatus = (message, _) => status.Add(message),
                OnSoundbitePlay = path => plays.Add(Path.GetFileName(path)),
                OnDialogRefresh = () => refreshes++,
            };

            int index = 0;
            foreach (var expected in scenario.GetProperty("results").EnumerateArray())
            {
                status.Clear();
                plays.Clear();
                refreshes = 0;
                string text = expected.GetProperty("text").GetString()!;

                bool handled = handler.Handle(expected.GetProperty("nick").GetString()!, text);

                var problems = new List<string>();
                if (handled != expected.GetProperty("handled").GetBoolean()) problems.Add($"handled={handled}");
                var wantStatus = expected.GetProperty("status").EnumerateArray().Select(s => s.GetString()!).ToList();
                if (!status.SequenceEqual(wantStatus))
                    problems.Add($"status [{string.Join(" | ", status)}] expected [{string.Join(" | ", wantStatus)}]");
                var wantPlays = expected.GetProperty("plays").EnumerateArray().Select(s => s.GetString()!).ToList();
                if (!plays.SequenceEqual(wantPlays)) problems.Add($"plays [{string.Join(",", plays)}]");
                if (refreshes != expected.GetProperty("refreshes").GetInt32()) problems.Add($"refreshes={refreshes}");
                var wantVoices = expected.GetProperty("custom_voices").EnumerateObject().ToDictionary(p => p.Name,
                    p => new CustomVoice(p.Value.GetProperty("voice_name").GetString()!,
                        p.Value.GetProperty("speed").GetInt32(), p.Value.GetProperty("volume").GetInt32()));
                if (wantVoices.Count != filter.CustomVoices.Count
                    || wantVoices.Any(kv => !filter.CustomVoices.TryGetValue(kv.Key, out var got) || got != kv.Value))
                    problems.Add("custom voices differ: " + string.Join(", ", filter.CustomVoices.Select(kv => $"{kv.Key}={kv.Value}")));
                if (problems.Count > 0)
                    failures.Add($"[{name} #{index}] {GoldenData.Show(text)}: {string.Join("; ", problems)}");
                index++;
            }
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}
