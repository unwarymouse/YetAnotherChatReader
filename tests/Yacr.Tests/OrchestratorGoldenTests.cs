using System.Text.Json;
using Xunit;
using Yacr.Audio.Chat;
using Yacr.Audio.Playback;
using Yacr.Core;
using Yacr.Core.Chat;
using Yacr.Core.InlineTags;
using Yacr.Core.Settings;
using Yacr.Core.Soundbites;
using Yacr.Core.Voices;

namespace Yacr.Tests;

public class OrchestratorGoldenTests
{
    private static readonly JsonElement Golden = Load();

    private static JsonElement Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "orchestrator_golden.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.Clone();
    }

    /// <summary>Records every queue call in the shape the Python
    /// generator wrote them.</summary>
    private sealed class RecordingQueue : ISpeechQueue
    {
        public readonly List<object?[]> Calls = new();
        public int NextSeq { get; private set; }

        private int Add(params object?[] call)
        {
            Calls.Add(call);
            return NextSeq++;
        }

        public int Enqueue(string text, VoiceInfo voice, int sliderSpeed, double volume,
            IReadOnlyList<string>? effects = null, double pan = 0.0) =>
            Add("tts", text, voice.FullId, sliderSpeed, volume, effects, pan);

        public int EnqueueAudio(string path, double volume, int speed = 100,
            IReadOnlyList<string>? effects = null, double pan = 0.0) =>
            Add("audio", Path.GetFileName(path), volume, speed, effects, pan);

        public int EnqueueDelay(double seconds) => Add("delay", seconds);

        public int EnqueueAudioMix(IReadOnlyList<string> paths, IReadOnlyList<double> offsets, double volume,
            int speed, IReadOnlyList<string>? effects, double pan, TrailingTts? trailingTts) =>
            Add("mix", paths.Select(Path.GetFileName).ToArray(), offsets.ToArray(), volume, speed, effects, pan,
                trailingTts is null
                    ? null
                    : new object?[]
                    {
                        trailingTts.Text, trailingTts.Voice.FullId, trailingTts.SliderSpeed, trailingTts.Volume,
                        trailingTts.Effects, trailingTts.Pan, trailingTts.OffsetSeconds,
                    });

        public int EnqueueMusicSet(AudioClip music, double gain) =>
            Add("music_set", music.Frames, music.SampleRate, gain);

        public int EnqueueMusicClear() => Add("music_clear");

        public int EnqueueMusicState(MusicStateChange change)
        {
            var map = new Dictionary<string, object?>();
            if (change.VolumeOverride is { } v) map["volume_override"] = v;
            if (change.Pan is { } p) map["pan"] = p;
            if (change.SpeedMult is { } s) map["speed_mult"] = s;
            if (change.PitchMult is { } pi) map["pitch_mult"] = pi;
            if (change.Effects is { } e) map["effects"] = e;
            if (change.PendingFadein is { } fi) map["pending_fadein"] = fi;
            if (change.StartFadeout is { } fo) map["start_fadeout"] = fo;
            if (change.StartPause is { } sp) map["start_pause"] = sp;
            return Add("music_state", map);
        }
    }

    private sealed class FakeMusic : IMusicLibrary
    {
        private readonly Dictionary<string, int> _frames;

        public FakeMusic(JsonElement golden)
        {
            _frames = golden.GetProperty("music").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
            Gain = golden.GetProperty("music_gain").GetDouble();
        }

        public double Gain { get; }

        public AudioClip? GetAudio(string? name) =>
            _frames.TryGetValue((name ?? "").Trim().ToLowerInvariant(), out int frames)
                ? new AudioClip(new float[frames], 24000)
                : null;
    }

    private static bool JsonEqual(JsonElement a, JsonElement b)
    {
        if (a.ValueKind == JsonValueKind.Number && b.ValueKind == JsonValueKind.Number)
            return Math.Abs(a.GetDouble() - b.GetDouble()) < 1e-9;
        if (a.ValueKind != b.ValueKind) return false;
        switch (a.ValueKind)
        {
            case JsonValueKind.Array:
                if (a.GetArrayLength() != b.GetArrayLength()) return false;
                for (int i = 0; i < a.GetArrayLength(); i++)
                {
                    if (!JsonEqual(a[i], b[i])) return false;
                }
                return true;
            case JsonValueKind.Object:
                var pa = a.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
                var pb = b.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
                return pa.Count == pb.Count && pa.All(kv => pb.TryGetValue(kv.Key, out var other) && JsonEqual(kv.Value, other));
            case JsonValueKind.String:
                return a.GetString() == b.GetString();
            default:
                return true;
        }
    }

    private static List<(string, string)> PairList(JsonElement cfg, string name) =>
        cfg.TryGetProperty(name, out var list)
            ? list.EnumerateArray().Select(p => (p[0].GetString()!, p[1].GetString()!)).ToList()
            : new List<(string, string)>();

    [Fact]
    public void Every_message_produces_the_same_queue_calls_and_status_as_python()
    {
        var failures = new List<string>();
        int messages = 0;

        // Voices: one fake engine per kind in the golden voice list.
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
            settings.SavePairs("chat_soundbite_aliases", PairList(cfg, "aliases"));
            settings.SavePairs("chat_voice_pool", PairList(cfg, "voice_pool"));
            if (cfg.TryGetProperty("presets", out var presetMap))
            {
                settings.SaveStringMap("chat_inline_presets",
                    presetMap.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!));
            }

            var engines = voiceList.GroupBy(v => v.Kind).Select(g =>
            {
                var engine = new FakeEngine(g.Key, $"[{g.Key}]");
                engine.VoicesToReturn.AddRange(g);
                return (ITtsEngine)engine;
            }).ToList();
            var voices = new VoiceController(settings, engines, "voices");
            voices.Refresh();
            var queue = new RecordingQueue();
            var status = new List<string>();
            var speaker = new ChatSpeaker(voices, new ChatFilterPipeline(settings), queue, settings,
                new SoundbitesController(settings, soundDir), new PresetsController(settings), new FakeMusic(Golden))
            {
                ShowStatus = (message, _) => status.Add(message),
            };
            var defaults = (voices.Voices[0],
                cfg.TryGetProperty("default_speed", out var ds) ? ds.GetInt32() : 100,
                cfg.TryGetProperty("default_volume", out var dv) ? dv.GetDouble() : 1.0);

            int index = 0;
            foreach (var expected in scenario.GetProperty("results").EnumerateArray())
            {
                messages++;
                string text = expected.GetProperty("text").GetString()!;
                queue.Calls.Clear();
                status.Clear();

                bool returned = speaker.EnqueueChatSpeech(text, expected.GetProperty("nick").GetString()!, defaults);

                using var actualCalls = JsonDocument.Parse(JsonSerializer.Serialize(queue.Calls));
                var problems = new List<string>();
                if (returned != expected.GetProperty("returned").GetBoolean()) problems.Add($"returned {returned}");
                if (!JsonEqual(actualCalls.RootElement, expected.GetProperty("calls")))
                    problems.Add($"calls\n    got      {JsonSerializer.Serialize(queue.Calls)}\n    expected {expected.GetProperty("calls").GetRawText().ReplaceLineEndings("").Replace("  ", "")}");
                var expectedStatus = expected.GetProperty("status").EnumerateArray().Select(s => s.GetString()!).ToList();
                if (!status.SequenceEqual(expectedStatus))
                    problems.Add($"status\n    got      {string.Join(" | ", status)}\n    expected {string.Join(" | ", expectedStatus)}");
                if (problems.Count > 0)
                    failures.Add($"[{name} #{index}] {GoldenData.Show(text)}: {string.Join("; ", problems)}");
                index++;
            }
        }

        Assert.Equal(87, messages);
        Assert.True(failures.Count == 0, $"{failures.Count} message(s) differ:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void An_inline_action_starts_the_cooldown_and_a_cursor_change_does_not()
    {
        var settings = new SettingsStore(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
        settings.SetBool("chat_soundbites_enabled", true);
        settings.SetInt("chat_soundbite_cooldown", 60);
        var soundDir = TestDirs.NewTempDir();
        File.WriteAllText(Path.Combine(soundDir, "fart.ogg"), "x");
        settings.SaveSoundbites(new[] { new SoundbiteEntry("fart", "fart.ogg") });
        var engine = new FakeEngine("fake", "[Fake]");
        engine.VoicesToReturn.Add(new VoiceInfo("fake", "v1", "[Fake] v1"));
        var voices = new VoiceController(settings, new ITtsEngine[] { engine }, "voices");
        voices.Refresh();
        var soundbites = new SoundbitesController(settings, soundDir);
        var speaker = new ChatSpeaker(voices, new ChatFilterPipeline(settings), new RecordingQueue(), settings,
            soundbites, new PresetsController(settings))
        {
            CurrentMainVoice = () => voices.Voices[0],
        };

        speaker.EnqueueChatSpeech("*slow* hello", "alice");
        Assert.False(soundbites.IsOnCooldown("alice").Blocked);

        speaker.EnqueueChatSpeech("*fart*", "alice");
        Assert.True(soundbites.IsOnCooldown("alice").Blocked);
    }
}
