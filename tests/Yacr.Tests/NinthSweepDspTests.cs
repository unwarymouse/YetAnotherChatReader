using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Net;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Xunit;
using Yacr.Audio.Edge;
using Yacr.Audio.Effects;
using Yacr.Audio.Engines;
using Yacr.Core;
using Yacr.Core.Settings;

namespace Yacr.Tests;

/// <summary>Regression tests for bugs found in the ninth review sweep
/// (TTS engines, Edge protocol, Piper and the DSP effects).</summary>
public class NinthSweepDspTests
{
    // ---- Piper discovery survives an unreadable sub-folder ---------------

    private static readonly FileSystemAccessRule DenyList =
        new(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);

    private static void SetListDenied(string dir, bool denied)
    {
        var info = new DirectoryInfo(dir);
        var acl = info.GetAccessControl();
        if (denied) acl.AddAccessRule(DenyList);
        else acl.RemoveAccessRule(DenyList);
        info.SetAccessControl(acl);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivilege
    {
        public uint Count;
        public uint LuidLow;
        public int LuidHigh;
        public uint Attributes;
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(SafeAccessTokenHandle existing, uint access, IntPtr attributes,
        int impersonationLevel, int tokenType, out SafeAccessTokenHandle duplicate);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LookupPrivilegeValue(string? system, string name, out long luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(SafeAccessTokenHandle token, bool disableAll,
        ref TokenPrivilege newState, int length, IntPtr previous, IntPtr returnLength);

    /// <summary>Runs <paramref name="action"/> as the current user without
    /// the backup/restore privileges (enabled in elevated shells), which
    /// would otherwise let the folder be listed despite the deny rule.</summary>
    private static T RunWithoutBackupPrivilege<T>(Func<T> action)
    {
        using var self = WindowsIdentity.GetCurrent(TokenAccessLevels.Duplicate | TokenAccessLevels.Query);
        const uint allAccess = 0xF01FF;
        if (!DuplicateTokenEx(self.AccessToken, allAccess, IntPtr.Zero, 2 /* impersonation */, 2 /* impersonation token */,
                out var token))
            throw new Win32Exception();
        using (token)
        {
            foreach (var name in new[] { "SeBackupPrivilege", "SeRestorePrivilege" })
            {
                if (!LookupPrivilegeValue(null, name, out var luid)) throw new Win32Exception();
                var state = new TokenPrivilege
                {
                    Count = 1, LuidLow = (uint)luid, LuidHigh = (int)(luid >> 32), Attributes = 4 /* removed */,
                };
                // Fails harmlessly (ERROR_NOT_ALL_ASSIGNED) when the token lacks it.
                AdjustTokenPrivileges(token, false, ref state, Marshal.SizeOf<TokenPrivilege>(), IntPtr.Zero, IntPtr.Zero);
            }
            return WindowsIdentity.RunImpersonated(token, action);
        }
    }

    [Fact]
    public void Piper_voices_are_listed_even_when_a_sub_folder_cannot_be_read()
    {
        var dir = TestDirs.NewTempDir();
        File.WriteAllText(Path.Combine(dir, "a_voice.onnx"), "");
        var nested = Directory.CreateDirectory(Path.Combine(dir, "more")).FullName;
        File.WriteAllText(Path.Combine(nested, "b_voice.onnx"), "");
        var hidden = Directory.CreateDirectory(Path.Combine(dir, "hidden")).FullName;
        File.SetAttributes(hidden, FileAttributes.Directory | FileAttributes.Hidden);
        File.WriteAllText(Path.Combine(hidden, "c_voice.onnx"), "");
        var locked = Directory.CreateDirectory(Path.Combine(dir, "locked")).FullName;
        File.WriteAllText(Path.Combine(locked, "d_voice.onnx"), "");
        SetListDenied(locked, true);
        try
        {
            using var engine = new PiperEngine(dir);

            var voices = RunWithoutBackupPrivilege(engine.Discover);

            // The readable voices, hidden folders included as before.
            Assert.Equal(new[] { "a_voice.onnx", "c_voice.onnx", "b_voice.onnx" }, voices.Select(v => v.Id));
        }
        finally
        {
            SetListDenied(locked, false);
        }
    }

    // ---- Piper voices are listed in the Python reference's order ---------

    [Fact]
    public void Piper_voices_are_sorted_like_python_sorted_paths()
    {
        var dir = TestDirs.NewTempDir();
        foreach (var name in new[] { "ab.onnx", "a_b.onnx", "en-b.onnx", "Z.onnx", "en_US-x.onnx" })
            File.WriteAllText(Path.Combine(dir, name), "");
        var en = Directory.CreateDirectory(Path.Combine(dir, "en")).FullName;
        File.WriteAllText(Path.Combine(en, "a.onnx"), "");
        using var engine = new PiperEngine(dir);

        var ids = engine.Discover().Select(v => v.Id);

        // sorted(Path(dir).rglob("*.onnx")) on Windows (CPython 3.10):
        // lower-cased parts compared one by one, a folder before "en-b".
        Assert.Equal(new[] { "a_b.onnx", "ab.onnx", "a.onnx", "en-b.onnx", "en_US-x.onnx", "Z.onnx" }, ids);
    }

    // ---- Any voice-list fetch failure ends "Loading" -----------------------

    private sealed class StubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var content = new ByteArrayContent(Encoding.UTF8.GetBytes("[]"));
            content.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=not-a-charset");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    /// <summary>Reads the voice list the way EdgeTransport does, from a
    /// stub server whose reply names a charset that does not exist.</summary>
    private sealed class BadCharsetTransport : IEdgeTransport
    {
        private readonly HttpClient _http = new(new StubHandler());
        public int Fetches;

        public async Task<string> FetchVoiceListJsonAsync(CancellationToken ct)
        {
            Interlocked.Increment(ref Fetches);
            using var response = await _http.GetAsync("https://stub.invalid/voices", ct);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(ct);
        }

        public Task<byte[]> SynthesizeAsync(string serverVoiceName, string rate, string escapedText, CancellationToken ct) =>
            throw new NotSupportedException();

        public void Dispose() => _http.Dispose();
    }

    [Fact]
    public async Task Edge_voice_list_fetch_failing_in_an_unexpected_way_still_ends_loading()
    {
        var dir = TestDirs.NewTempDir();
        var transport = new BadCharsetTransport();
        using var engine = new EdgeEngine(new SettingsStore(Path.Combine(dir, "settings.json")),
            Path.Combine(dir, "edge_voices.json"), transport, _ => new AudioClip(new float[1], 24000), "en-US");
        int changes = 0;
        var status = new List<string>();
        engine.VoiceListChanged += () => Interlocked.Increment(ref changes);
        engine.Status += m => { lock (status) status.Add(m); };

        Assert.Empty(engine.Discover());
        await engine.PendingFetch.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(TaskStatus.RanToCompletion, engine.PendingFetch.Status);
        Assert.Equal(1, changes);                               // the UI stops saying "Loading"
        lock (status) Assert.Contains(status, m => m.StartsWith("Edge voice list could not be loaded"));
        Assert.False(engine.IsFetching);

        // The failure is remembered: discovering again does not refetch at once.
        Assert.Empty(engine.Discover());
        await engine.PendingFetch.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, transport.Fetches);
    }

    // ---- Pan keeps whole stereo frames only --------------------------------

    [Fact]
    public void Pan_drops_a_dangling_half_frame_like_apply_does()
    {
        var clip = new AudioClip(new[] { 0.5f, -0.5f, 0.2f }, 22050, 2);

        var panned = AudioEffects.ApplyPan(clip, 0.5);

        Assert.Equal(AudioEffects.Apply("robot", clip).Samples.Length, panned.Samples.Length);
        Assert.Equal(2, panned.Samples.Length);
        Assert.Equal(2, panned.Channels);
        double angle = 1.5 * Math.PI / 4.0;
        Assert.Equal(0.5f * (float)Math.Cos(angle), panned.Samples[0], 6);
        Assert.Equal(-0.5f * (float)Math.Sin(angle), panned.Samples[1], 6);
    }
}
