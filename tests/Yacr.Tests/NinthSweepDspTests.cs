using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using Xunit;
using Yacr.Audio.Engines;
using Yacr.Core;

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
}
