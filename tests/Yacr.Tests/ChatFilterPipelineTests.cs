using System.Text.Json;
using Xunit;
using Yacr.Core.Chat;
using Yacr.Core.Settings;

namespace Yacr.Tests;

public class ChatFilterPipelineTests
{
    private static SettingsStore NewSettings() =>
        new(Path.Combine(TestDirs.NewTempDir(), "settings.json"));

    private static List<(string, string)> Pairs(JsonElement cfg, string name) =>
        cfg.TryGetProperty(name, out var list)
            ? list.EnumerateArray().Select(p => (p[0].GetString()!, p[1].GetString()!)).ToList()
            : new List<(string, string)>();

    private static HashSet<string> Emotes(JsonElement cfg, string name) =>
        cfg.TryGetProperty("emotes", out var e) && e.TryGetProperty(name, out var list)
            ? list.EnumerateArray().Select(x => x.GetString()!).ToHashSet()
            : new HashSet<string>();

    [Fact]
    public void Whole_pipeline_matches_python_on_every_golden_scenario()
    {
        var failures = new List<string>();
        foreach (var cfg in GoldenData.Chat.GetProperty("pipelines").EnumerateArray())
        {
            var settings = NewSettings();
            if (cfg.TryGetProperty("bools", out var bools))
            {
                foreach (var b in bools.EnumerateObject()) settings.SetBool(b.Name, b.Value.GetBoolean());
            }
            if (cfg.TryGetProperty("ints", out var ints))
            {
                foreach (var n in ints.EnumerateObject()) settings.SetInt(n.Name, n.Value.GetInt32());
            }
            if (cfg.TryGetProperty("blocked", out var blocked))
                settings.SaveStringList("chat_blocked_words", blocked.EnumerateArray().Select(x => x.GetString()!).ToList());
            settings.SavePairs("chat_replacements", Pairs(cfg, "replacements"));
            settings.SavePairs("chat_name_replacements", Pairs(cfg, "name_replacements"));
            settings.SavePairs("chat_pronunciations", Pairs(cfg, "pronunciations"));

            var pipe = new ChatFilterPipeline(settings);
            pipe.UpdateEmotes(Emotes(cfg, "ffz"), Emotes(cfg, "bttv"), Emotes(cfg, "7tv"));

            string name = cfg.GetProperty("name").GetString()!;
            var messages = cfg.GetProperty("messages").EnumerateArray().ToList();
            var results = cfg.GetProperty("results").EnumerateArray().ToList();
            string? lastSpoken = null;
            for (int i = 0; i < messages.Count; i++)
            {
                var m = messages[i];
                string nick = m.GetProperty("nick").GetString()!;
                string text = m.GetProperty("text").GetString()!;
                bool isAction = m.TryGetProperty("is_action", out var a) && a.GetBoolean();
                string emotesTag = m.TryGetProperty("emotes_tag", out var t) ? t.GetString()! : "";
                bool intro = m.TryGetProperty("intro", out var j) && j.GetBoolean();

                var result = pipe.ProcessIncoming(nick, text, isAction, emotesTag, lastSpoken, intro);
                if (result.Skip is null && result.AdvanceLastSpoken) lastSpoken = nick;

                string? expectedSkip = results[i].GetProperty("skip").GetString();
                string expectedText = results[i].GetProperty("speak_text").GetString()!;
                if (result.Skip != expectedSkip || result.SpeakText != expectedText)
                {
                    failures.Add($"[{name} #{i}] {GoldenData.Show(text)} => skip={result.Skip ?? "null"} " +
                                 $"{GoldenData.Show(result.SpeakText)}, expected skip={expectedSkip ?? "null"} " +
                                 GoldenData.Show(expectedText));
                }
            }
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void InferMoodTag_matches_python()
    {
        var settings = NewSettings();
        settings.SetBool("chat_infer_voice_mood", true);
        var pipe = new ChatFilterPipeline(settings);

        GoldenData.CheckPairs("mood", pipe.InferMoodTag);
    }

    [Fact]
    public void InferMoodTag_is_empty_when_the_toggle_is_off()
    {
        Assert.Equal("", new ChatFilterPipeline(NewSettings()).InferMoodTag("HEY EVERYONE LOOK AT THIS"));
    }

    [Fact]
    public void Defaults_match_the_python_app()
    {
        var pipe = new ChatFilterPipeline(NewSettings());

        Assert.True(pipe.SkipUrls);
        Assert.True(pipe.SkipDuplicates);
        Assert.True(pipe.SkipEmoji);
        Assert.True(pipe.FilterNative && pipe.FilterFfz && pipe.FilterBttv && pipe.Filter7Tv);
        Assert.True(pipe.FilterSwears);
        Assert.True(pipe.FilterRepetitive);
        Assert.False(pipe.NormalizeText || pipe.UsePronunciation || pipe.AutocorrectText);
        Assert.False(pipe.InferVoiceMood || pipe.VoiceCommandEnabled);
        Assert.Equal(35, pipe.WordLimit);
        Assert.Equal(15, pipe.WordCharLimit);
        Assert.Equal(0, pipe.MinMessageCount);
    }

    [Fact]
    public void Setters_persist_and_clamp()
    {
        var settings = NewSettings();
        var pipe = new ChatFilterPipeline(settings);

        pipe.SetSkipUrls(false);
        pipe.SetWordLimit(0);
        pipe.SetWordCharLimit(-5);
        pipe.SetMinMessageCount(3);
        pipe.BlockedWords.Add("banana");
        pipe.SaveBlockedWords();
        pipe.Replacements.Add(("cool", "lame"));
        pipe.SaveReplacements();
        pipe.CustomVoices["alice"] = new CustomVoice("sapi:Zira", 120, 80);
        pipe.SaveCustomVoices();

        var reloaded = new ChatFilterPipeline(settings);
        Assert.False(reloaded.SkipUrls);
        Assert.Equal(1, reloaded.WordLimit);
        Assert.Equal(0, reloaded.WordCharLimit);
        Assert.Equal(3, reloaded.MinMessageCount);
        Assert.Equal(new[] { "banana" }, reloaded.BlockedWords);
        Assert.Equal(("cool", "lame"), Assert.Single(reloaded.Replacements));
        Assert.Equal(new CustomVoice("sapi:Zira", 120, 80), reloaded.CustomVoices["alice"]);
    }

    [Fact]
    public void Timed_mutes_expire_and_permanent_mutes_persist()
    {
        double now = 1000;
        var settings = NewSettings();
        var pipe = new ChatFilterPipeline(settings, () => now);

        pipe.Mute("Alice", 60);
        pipe.Mute("bob", null);
        pipe.Mute("  ", 60);                       // blank nick ignored

        Assert.True(pipe.IsMuted("ALICE"));
        Assert.True(pipe.IsMuted("bob"));
        Assert.Equal(2, pipe.MutedUsers.Count);
        Assert.Equal("muted", pipe.CheckPreFilters("alice", "hi"));

        now = 1061;
        Assert.False(pipe.IsMuted("alice"));       // expired and pruned
        Assert.True(pipe.IsMuted("bob"));
        Assert.Single(pipe.MutedUsers);

        var reloaded = new ChatFilterPipeline(settings, () => now);
        Assert.True(reloaded.IsMuted("bob"));
        Assert.False(reloaded.IsMuted("alice"));

        reloaded.Unmute("BOB");
        Assert.False(reloaded.IsMuted("bob"));
    }

    [Fact]
    public void Mutes_already_expired_are_dropped_on_load()
    {
        double now = 1000;
        var settings = NewSettings();
        new ChatFilterPipeline(settings, () => now).Mute("alice", 10);

        now = 5000;
        Assert.Empty(new ChatFilterPipeline(settings, () => now).MutedUsers);
    }

    [Fact]
    public void Custom_voice_loader_tolerates_bad_entries_and_legacy_ids()
    {
        var path = Path.Combine(TestDirs.NewTempDir(), "settings.json");
        File.WriteAllText(path, """
        { "chat_custom_voices": {
            "Alice": { "voice_name": "x.onnx", "speed": "150", "volume": "oops" },
            "bob":   { "speed": 100 },
            "carol": "nope",
            "dave":  { "voice_name": "sapi:Zira" } },
          "chat_replacements": [ ["a", "b"], ["only-one"], [1, 2], "junk" ],
          "chat_blocked_words": [ "ok", 5, null ] }
        """);
        var pipe = new ChatFilterPipeline(new SettingsStore(path));

        Assert.Equal(new CustomVoice("piper:x.onnx", 150, 100), pipe.CustomVoices["alice"]);
        Assert.Equal(new CustomVoice("sapi:Zira", 100, 100), pipe.CustomVoices["dave"]);
        Assert.Equal(2, pipe.CustomVoices.Count);
        Assert.Equal(("a", "b"), Assert.Single(pipe.Replacements));
        Assert.Equal(new[] { "ok" }, pipe.BlockedWords);
    }

    [Fact]
    public void FindPoolVoiceId_prefers_exact_then_substring()
    {
        var pipe = new ChatFilterPipeline(NewSettings());
        Assert.Null(pipe.FindPoolVoiceId("anything"));     // empty pool

        pipe.VoicePool.Add(("piper:a.onnx", "dagoth ur"));
        pipe.VoicePool.Add(("piper:b.onnx", "dagoth"));
        pipe.SaveVoicePool();

        Assert.Equal("piper:b.onnx", pipe.FindPoolVoiceId(" DAGOTH "));
        Assert.Equal("piper:a.onnx", pipe.FindPoolVoiceId("ur"));
        Assert.Null(pipe.FindPoolVoiceId("nobody"));
        Assert.Null(pipe.FindPoolVoiceId("   "));
    }

    [Fact]
    public void Turning_duplicates_off_clears_the_recent_ring()
    {
        var pipe = new ChatFilterPipeline(NewSettings());
        pipe.RecordSpoken("hello");
        Assert.True(pipe.CheckDuplicate("Hello!"));

        pipe.SetSkipDuplicates(false);
        pipe.SetSkipDuplicates(true);

        Assert.False(pipe.CheckDuplicate("hello"));
    }

    [Fact]
    public void Recent_ring_holds_only_the_last_twenty()
    {
        var pipe = new ChatFilterPipeline(NewSettings());
        for (int i = 0; i < 21; i++) pipe.RecordSpoken($"message {i}");

        Assert.False(pipe.CheckDuplicate("message 0"));
        Assert.True(pipe.CheckDuplicate("message 1"));
    }
}
