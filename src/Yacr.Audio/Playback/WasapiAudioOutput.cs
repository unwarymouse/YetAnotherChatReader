using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Yacr.Core;

namespace Yacr.Audio.Playback;

/// <summary>Plays clips on a WASAPI render device in shared mode. The
/// clip is converted to stereo at the device's mix rate first, so any
/// source rate works (soundbite speed uses odd rates in later stages).
/// <para>Play blocks for the length of the clip, so it is only ever
/// called from the speak worker thread.</para></summary>
public sealed class WasapiAudioOutput : IAudioOutput
{
    private readonly object _gate = new();
    private WasapiPlayer? _current;

    /// <summary>Endpoint id from <see cref="AudioDevices.List"/>; null or
    /// empty selects the system default.</summary>
    public string? DeviceId { get; set; }

    public void Play(AudioClip clip, Action? onStarted = null) => Play(clip, onStarted, static () => false);

    public void Play(AudioClip clip, Action? onStarted, Func<bool> cancelled)
    {
        if (clip.Samples.Length == 0 || clip.SampleRate <= 0) return;

        using var enumerator = new MMDeviceEnumerator();
        using var device = ResolveDevice(enumerator, DeviceId);
        int mixRate;
        using (var client = device.CreateAudioClient())
            mixRate = client.MixFormat.SampleRate;

        ISampleProvider source = new ClipSampleProvider(clip);
        if (clip.Channels == 1) source = new MonoToStereoSampleProvider(source);
        if (source.WaveFormat.SampleRate != mixRate)
            source = new WdlResamplingSampleProvider(source, mixRate);

        using var done = new ManualResetEventSlim(false);
        Exception? error = null;
        // The player may capture SynchronizationContext.Current and post
        // PlaybackStopped to it. Clear it so the event is raised on the
        // playback thread and can never wait on the thread blocked here.
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        WasapiPlayer created;
        try
        {
            created = new WasapiPlayerBuilder()
                .WithDevice(device)
                .WithSharedMode()
                .WithEventSync()
                .WithLatency(60)
                .Build();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
        using var output = created;
        output.PlaybackStopped += (_, e) =>
        {
            error = e.Exception;
            done.Set();
        };
        output.Init(source);

        try
        {
            // Started under the lock, so a Stop() either sees the player
            // running or came first and is seen by cancelled().
            lock (_gate)
            {
                if (cancelled()) return;
                _current = output;
                output.Play();
            }
            onStarted?.Invoke();
            done.Wait();
        }
        finally
        {
            lock (_gate) _current = null;
        }
        if (error != null) throw error;
    }

    public void Stop() => Stop(static () => true);

    public void Stop(Func<bool> stillWanted)
    {
        // Checked under the lock Play starts a clip under, so the clip
        // playing is the one the check is about.
        lock (_gate)
        {
            if (!stillWanted()) return;
            try
            {
                _current?.Stop();
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Audio stop failed: {ex.Message}");
            }
        }
    }

    /// <summary>The render endpoint for <paramref name="deviceId"/>, or
    /// the system default when it is blank, unplugged or unknown.</summary>
    internal static MMDevice ResolveDevice(MMDeviceEnumerator enumerator, string? deviceId)
    {
        if (!string.IsNullOrEmpty(deviceId))
        {
            try
            {
                var device = enumerator.GetDevice(deviceId);
                if (device.State == DeviceState.Active) return device;
                device.Dispose();
            }
            catch (Exception)
            {
                // Unplugged or unknown device: fall through to the default.
            }
        }
        return enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
    }
}
