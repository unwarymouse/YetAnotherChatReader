using System.Diagnostics;
using Xunit;
using Yacr.Audio.Playback;
using Yacr.Core;

namespace Yacr.Tests;

public class WasapiAudioOutputTests
{
    private static AudioClip QuietTone(double seconds, int sampleRate = 22050)
    {
        var samples = new float[(int)(seconds * sampleRate)];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = 0.03f * MathF.Sin(2 * MathF.PI * 440f * i / sampleRate);
        return new AudioClip(samples, sampleRate);
    }

    [Fact]
    public void Device_list_starts_with_the_system_default()
    {
        var devices = AudioDevices.List();

        Assert.NotEmpty(devices);
        Assert.Equal("", devices[0].Id);
        Assert.Equal(AudioDevices.DefaultName, devices[0].Name);
    }

    [Fact]
    public void Play_blocks_for_about_the_clip_duration()
    {
        if (AudioDevices.List().Count < 2) return;   // no real output device on this machine
        var output = new WasapiAudioOutput();
        bool started = false;
        var sw = Stopwatch.StartNew();

        output.Play(QuietTone(0.4), () => started = true);

        sw.Stop();
        Assert.True(started);
        Assert.InRange(sw.Elapsed.TotalSeconds, 0.3, 3.0);
    }

    [Fact]
    public void Stop_from_another_thread_ends_playback_early()
    {
        if (AudioDevices.List().Count < 2) return;
        var output = new WasapiAudioOutput();
        var sw = Stopwatch.StartNew();

        output.Play(QuietTone(5.0), () => Task.Run(() =>
        {
            Thread.Sleep(300);
            output.Stop();
        }));

        sw.Stop();
        Assert.InRange(sw.Elapsed.TotalSeconds, 0.2, 3.0);
    }

    [Fact]
    public void Unknown_device_id_falls_back_to_the_default()
    {
        if (AudioDevices.List().Count < 2) return;
        var output = new WasapiAudioOutput { DeviceId = "{not-a-real-device-id}" };

        output.Play(QuietTone(0.2));   // must not throw
    }
}
