using Xunit;
using Yacr.Audio.Engines;
using Yacr.Audio.Playback;
using Yacr.Core.Settings;
using Yacr.Core.Voices;

namespace Yacr.Tests;

public class EndToEndSpeakTests
{
    [VoiceFact]
    public void Piper_voice_is_spoken_through_the_default_device()
    {
        if (AudioDevices.List().Count < 2) return;   // no output device
        var settings = new SettingsStore(Path.Combine(TestDirs.NewTempDir(), "settings.json"));
        using var piper = new PiperEngine(TestVoices.VoicesDir);
        using var sapi = new SapiEngine();
        var voices = new VoiceController(settings, new ITtsEngine[] { piper, sapi }, TestVoices.VoicesDir);
        voices.Refresh();
        var voice = voices.FindById("piper:" + TestVoices.AnyId);
        Assert.NotNull(voice);

        using var worker = new SpeakWorker(voices.EngineFor, new WasapiAudioOutput());
        var done = new List<int>();
        var failed = new List<string>();
        worker.ItemDone += seq => { lock (done) done.Add(seq); };
        worker.Failed += msg => { lock (failed) failed.Add(msg); };
        worker.Start();

        int seq = worker.Enqueue("Stage one works.", voice!, 100, 0.15f);

        Assert.True(TestDirs.WaitFor(() => { lock (done) return done.Contains(seq); }, 30_000));
        Assert.Empty(failed);
    }
}
