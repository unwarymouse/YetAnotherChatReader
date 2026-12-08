using NAudio.CoreAudioApi;
using Yacr.Core;

namespace Yacr.Audio.Playback;

/// <summary>An output device. <see cref="Id"/> is empty for the system default.</summary>
public sealed record AudioDeviceInfo(string Id, string Name);

public static class AudioDevices
{
    public const string DefaultName = "(System default)";

    /// <summary>Active render devices, preceded by the system-default entry.</summary>
    public static IReadOnlyList<AudioDeviceInfo> List()
    {
        var list = new List<AudioDeviceInfo> { new("", DefaultName) };
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device)
                    list.Add(new AudioDeviceInfo(device.ID, device.FriendlyName));
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Audio device discovery failed", ex);
        }
        return list;
    }
}
