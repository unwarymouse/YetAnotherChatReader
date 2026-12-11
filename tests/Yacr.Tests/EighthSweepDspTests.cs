using System.Security.AccessControl;
using System.Security.Principal;
using Xunit;
using Yacr.Audio.Effects;
using Yacr.Audio.Engines;
using Yacr.Audio.Piper;
using Yacr.Core;

namespace Yacr.Tests;

/// <summary>Regression tests for bugs found in the eighth review sweep
/// (audio effects DSP and local TTS engines).</summary>
public class EighthSweepDspTests
{
    // ---- Echo taps: no int overflow at high (pitch-stacked) rates ---------

    [Fact]
    public void Hall_keeps_its_longest_tap_after_stacked_pitch_shifts()
    {
        // Seven chipmunk shifts take a 48 kHz clip to ~1.29 MHz; the 1900 ms
        // hall tap is then sr * 1900 = ~2.45e9 samples-ms, past int.MaxValue.
        var samples = new float[2_500_000];
        samples[0] = 1.0f;                      // a single impulse
        var clip = new AudioClip(samples, 48000);

        int rate = clip.SampleRate;
        for (int i = 0; i < 7; i++) rate = AudioEffects.Apply("pitch_chipmunk", new AudioClip(new float[1], rate)).SampleRate;
        int lastTap = (int)((long)rate * 1900 / 1000.0);
        Assert.True(lastTap < samples.Length, "test clip too short for the tap");

        var names = Enumerable.Repeat("pitch_chipmunk", 7).Append("hall");
        var result = AudioEffects.ApplyAll(names, clip);

        Assert.Equal(0.05f, result.Samples[lastTap], 5);
    }

    // ---- Piper discovery survives unreadable files and folders -----------

    private static readonly FileSystemAccessRule DenyRead =
        new(WindowsIdentity.GetCurrent().User!, FileSystemRights.ReadData, AccessControlType.Deny);

    private static void SetReadDenied(string path, bool denied)
    {
        var info = new FileInfo(path);
        var acl = info.GetAccessControl();
        if (denied) acl.AddAccessRule(DenyRead);
        else acl.RemoveAccessRule(DenyRead);
        info.SetAccessControl(acl);
    }

    [Fact]
    public void Language_label_of_an_unreadable_voice_config_is_null_not_an_exception()
    {
        var dir = TestDirs.NewTempDir();
        var json = Path.Combine(dir, "v.onnx.json");
        File.WriteAllText(json, """{ "language": { "name_english": "English" } }""");
        SetReadDenied(json, true);
        try
        {
            Assert.Null(PiperConfig.TryReadLanguageName(json));
        }
        finally
        {
            SetReadDenied(json, false);
        }
    }

    [Fact]
    public void Piper_voices_are_listed_even_when_one_voice_config_cannot_be_read()
    {
        var dir = TestDirs.NewTempDir();
        File.WriteAllText(Path.Combine(dir, "a_voice.onnx"), "");
        File.WriteAllText(Path.Combine(dir, "b_voice.onnx"), "");
        var json = Path.Combine(dir, "b_voice.onnx.json");
        File.WriteAllText(json, """{ "language": { "name_english": "English" } }""");
        SetReadDenied(json, true);
        try
        {
            using var engine = new PiperEngine(dir);

            var voices = engine.Discover();

            Assert.Equal(new[] { "a_voice.onnx", "b_voice.onnx" }, voices.Select(v => v.Id));
            Assert.Equal("[Piper] b_voice", voices[1].Label);
        }
        finally
        {
            SetReadDenied(json, false);
        }
    }
}
