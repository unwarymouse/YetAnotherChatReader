using Xunit;
using Yacr.Audio.Edge;
using Yacr.Audio.Engines;
using Yacr.Core;
using Yacr.Core.Chat;
using Yacr.Core.Settings;
using Yacr.Core.Voices;

namespace Yacr.Tests;

public class EdgeEngineTests
{
    private sealed class FakeTransport : IEdgeTransport
    {
        public string VoiceJson = EdgeVoiceCatalogTests.SampleJson;
        public Exception? FetchError;
        public int Fetches;
        public readonly List<(string Voice, string Rate, string Text)> Requests = new();

        public Task<string> FetchVoiceListJsonAsync(CancellationToken ct)
        {
            Fetches++;
            return FetchError != null ? Task.FromException<string>(FetchError) : Task.FromResult(VoiceJson);
        }

        public Task<byte[]> SynthesizeAsync(string serverVoiceName, string rate, string escapedText, CancellationToken ct)
        {
            Requests.Add((serverVoiceName, rate, escapedText));
            return Task.FromResult(new byte[] { (byte)Requests.Count, 7 });
        }

        public void Dispose() { }
    }

    private sealed class Rig
    {
        public readonly string Dir = TestDirs.NewTempDir();
        public readonly SettingsStore Settings;
        public readonly FakeTransport Transport = new();
        public readonly List<string> Status = new();
        public readonly List<byte[]> Decoded = new();
        public int Changes;
        public string CacheFile => Path.Combine(Dir, "edge_voices.json");

        public Rig() => Settings = new SettingsStore(Path.Combine(Dir, "settings.json"));

        public EdgeEngine NewEngine(string culture = "en-US")
        {
            var engine = new EdgeEngine(Settings, CacheFile, Transport, bytes =>
            {
                Decoded.Add(bytes);
                return new AudioClip(new float[] { 0.1f, 0.2f }, 24000);
            }, culture);
            engine.VoiceListChanged += () => Interlocked.Increment(ref Changes);
            engine.Status += message => { lock (Status) Status.Add(message); };
            return engine;
        }
    }

    private static void WaitForFetch(EdgeEngine engine, int seconds = 5) =>
        Assert.True(engine.PendingFetch.Wait(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void First_discovery_returns_at_once_and_fills_in_from_the_network()
    {
        var rig = new Rig();
        using var engine = rig.NewEngine();

        Assert.Empty(engine.Discover());                     // nothing cached yet: no waiting
        WaitForFetch(engine);

        Assert.Equal(1, rig.Changes);
        Assert.Equal(new[] { "en-US-AvaNeural", "en-US-GuyNeural" }, engine.Discover().Select(v => v.Id));
        Assert.Equal(new VoiceInfo("edge", "en-US-AvaNeural", "[Edge] en-US-AvaNeural  (en-US, Female)"), engine.Discover()[0]);
        Assert.Equal(1, rig.Transport.Fetches);              // later discoveries use what is in memory
        Assert.True(File.Exists(rig.CacheFile));
    }

    [Fact]
    public void A_cached_list_is_used_without_touching_the_network()
    {
        var rig = new Rig();
        File.WriteAllText(rig.CacheFile, EdgeVoiceCatalogTests.SampleJson);
        using var engine = rig.NewEngine("de-DE");

        Assert.Equal(new[] { "de-DE-KatjaNeural" }, engine.Discover().Select(v => v.Id));
        Assert.Equal(0, rig.Transport.Fetches);
    }

    [Fact]
    public void Selected_languages_filter_the_list_and_persist()
    {
        var rig = new Rig();
        File.WriteAllText(rig.CacheFile, EdgeVoiceCatalogTests.SampleJson);
        using var engine = rig.NewEngine();
        Assert.Equal(new[] { "en-US" }, engine.SelectedLocales);       // default: the system locale

        engine.SetSelectedLocales(new[] { "en-GB", "de-DE" });

        Assert.Equal(new[] { "en-GB-SoniaNeural", "de-DE-KatjaNeural" }, engine.Discover().Select(v => v.Id));
        Assert.Equal(new[] { "en-GB", "de-DE" }, rig.Settings.LoadStringList(EdgeEngine.LocalesKey));
        using var again = rig.NewEngine();
        Assert.Equal(new[] { "en-GB", "de-DE" }, again.SelectedLocales);

        engine.SetSelectedLocales(Array.Empty<string>());               // an explicit "none" stays none
        Assert.Empty(engine.Discover());
        Assert.Equal(0, rig.Transport.Fetches);
    }

    [Fact]
    public void The_all_languages_choice_lists_every_voice()
    {
        var rig = new Rig();
        File.WriteAllText(rig.CacheFile, EdgeVoiceCatalogTests.SampleJson);
        using var engine = rig.NewEngine();

        engine.SetSelectedLocales(new[] { EdgeEngine.AllLocales });

        Assert.Equal(5, engine.Discover().Count);
        Assert.Equal(new[] { "*" }, engine.SelectedLocales);
    }

    [Fact]
    public void Refresh_fetches_again_and_reports_only_real_changes()
    {
        var rig = new Rig();
        File.WriteAllText(rig.CacheFile, EdgeVoiceCatalogTests.SampleJson);
        using var engine = rig.NewEngine();
        engine.Discover();

        engine.RefreshVoiceList();
        WaitForFetch(engine);
        Assert.Equal(1, rig.Transport.Fetches);
        Assert.Equal(0, rig.Changes);                        // same list: nothing to redraw

        rig.Transport.VoiceJson = """[{"ShortName": "en-US-NewNeural", "Gender": "Male", "Locale": "en-US", "FriendlyName": "x - English (United States)"}]""";
        engine.RefreshVoiceList();
        WaitForFetch(engine);
        Assert.Equal(1, rig.Changes);
        Assert.Equal(new[] { "en-US-NewNeural" }, engine.Discover().Select(v => v.Id));
    }

    [Fact]
    public void A_failed_fetch_keeps_the_old_list_and_says_so()
    {
        var rig = new Rig();
        File.WriteAllText(rig.CacheFile, EdgeVoiceCatalogTests.SampleJson);
        using var engine = rig.NewEngine();
        rig.Transport.FetchError = new HttpRequestException("No such host is known.");

        engine.RefreshVoiceList();
        WaitForFetch(engine);

        Assert.Equal(2, engine.Discover().Count);
        Assert.Contains(rig.Status, s => s.StartsWith("Edge voice list could not be loaded", StringComparison.Ordinal));
    }

    [Fact]
    public void An_offline_first_run_does_not_retry_on_every_discovery()
    {
        var rig = new Rig();
        rig.Transport.FetchError = new HttpRequestException("offline");
        using var engine = rig.NewEngine();

        engine.Discover();
        WaitForFetch(engine);
        engine.Discover();
        engine.Discover();
        WaitForFetch(engine);

        Assert.Equal(1, rig.Transport.Fetches);
    }

    [Fact]
    public void An_empty_or_garbled_answer_is_not_cached()
    {
        var rig = new Rig();
        rig.Transport.VoiceJson = "<html>blocked</html>";
        using var engine = rig.NewEngine();

        engine.Discover();
        WaitForFetch(engine);

        Assert.False(File.Exists(rig.CacheFile));
        Assert.Contains(rig.Status, s => s.StartsWith("Edge voice list could not be loaded", StringComparison.Ordinal));
    }

    [Fact]
    public void Synth_sends_cleaned_text_at_the_slider_rate_and_decodes_the_reply()
    {
        var rig = new Rig();
        using var engine = rig.NewEngine();
        var voice = new VoiceInfo("edge", "en-US-AvaNeural", "x");

        var clip = engine.Synth("Tom & Jerry <3", voice, 150);

        Assert.Equal(("Microsoft Server Speech Text to Speech Voice (en-US, AvaNeural)", "+50%", "Tom &amp; Jerry &lt;3"),
            Assert.Single(rig.Transport.Requests));
        Assert.Equal(new byte[] { 1, 7 }, Assert.Single(rig.Decoded));
        Assert.Equal(24000, clip!.Value.SampleRate);
    }

    [Fact]
    public void Long_text_goes_out_in_pieces_and_comes_back_as_one_clip()
    {
        var rig = new Rig();
        using var engine = rig.NewEngine();
        string text = string.Join(" ", Enumerable.Repeat("word", 2000));         // ~10 KB

        engine.Synth(text, new VoiceInfo("edge", "en-US-AvaNeural", "x"), 100);

        Assert.Equal(3, rig.Transport.Requests.Count);
        Assert.All(rig.Transport.Requests, r => Assert.True(System.Text.Encoding.UTF8.GetByteCount(r.Text) <= 4096));
        Assert.Equal(new byte[] { 1, 7, 2, 7, 3, 7 }, Assert.Single(rig.Decoded));
    }

    [Fact]
    public void Blank_text_is_not_sent()
    {
        var rig = new Rig();
        using var engine = rig.NewEngine();

        Assert.Null(engine.Synth("  \n ", new VoiceInfo("edge", "en-US-AvaNeural", "x"), 100));
        Assert.Empty(rig.Transport.Requests);
    }

    [Fact]
    public void A_voice_name_the_service_cannot_address_is_an_error()
    {
        var rig = new Rig();
        using var engine = rig.NewEngine();

        var ex = Assert.Throws<InvalidOperationException>(() =>
            engine.Synth("hi", new VoiceInfo("edge", "not a voice", "x"), 100));
        Assert.Contains("not a voice", ex.Message);
    }

    [Fact]
    public void Network_failures_while_speaking_say_what_is_needed()
    {
        var rig = new Rig();
        var engine = new EdgeEngine(rig.Settings, rig.CacheFile, new ThrowingTransport(), _ => new AudioClip(new float[1], 24000), "en-US");

        var ex = Assert.Throws<InvalidOperationException>(() =>
            engine.Synth("hi", new VoiceInfo("edge", "en-US-AvaNeural", "x"), 100));
        Assert.StartsWith("Edge voice failed (it needs an internet connection)", ex.Message);
    }

    private sealed class ThrowingTransport : IEdgeTransport
    {
        public Task<string> FetchVoiceListJsonAsync(CancellationToken ct) => Task.FromResult("[]");

        public Task<byte[]> SynthesizeAsync(string serverVoiceName, string rate, string escapedText, CancellationToken ct) =>
            Task.FromException<byte[]>(new System.Net.WebSockets.WebSocketException("Unable to connect"));

        public void Dispose() { }
    }

    /// <summary>Talks to the real service. Off unless YACR_LIVE_EDGE=1.</summary>
    [Fact]
    public void Live_service_lists_voices_and_speaks()
    {
        if (Environment.GetEnvironmentVariable("YACR_LIVE_EDGE") != "1") return;

        var dir = TestDirs.NewTempDir();
        using var engine = new EdgeEngine(new SettingsStore(Path.Combine(dir, "settings.json")),
            Path.Combine(dir, "edge_voices.json"), cultureName: "en-US");
        engine.Discover();
        WaitForFetch(engine, 30);
        var voices = engine.Discover();
        Assert.True(voices.Count > 5, $"only {voices.Count} en-US voices; catalog has {engine.Catalog.Count}");
        Assert.True(engine.Catalog.Count > 200, $"catalog has {engine.Catalog.Count}");

        var clip = engine.Synth("Hello from the live test.", voices[0], 100)!.Value;
        Assert.Equal(24000, clip.SampleRate);
        Assert.Equal(1, clip.Channels);
        Assert.True(clip.Samples.Length > 12000, $"{clip.Samples.Length} samples");
        Assert.True(clip.Samples.Max(Math.Abs) > 0.05f);
    }
}
