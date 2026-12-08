using System.Runtime.InteropServices;

namespace Yacr.Audio.Piper;

/// <summary>P/Invoke surface of espeak-ng.dll (built by tools/build-espeak.ps1
/// from the same espeak-ng commit piper-tts 1.4.2 links).</summary>
internal static class EspeakNative
{
    private const string Lib = "espeak-ng";

    internal const int AudioOutputSynchronous = 2;
    internal const int CharsAuto = 0;
    internal const int PhonemesIpa = 0x02;

    /// <summary>espeakINITIALIZE_DONT_EXIT: without it espeak-ng calls exit() when
    /// its data cannot be loaded, ending the whole app.</summary>
    internal const int InitializeDontExit = 0x8000;

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int espeak_Initialize(
        int output, int buflength, [MarshalAs(UnmanagedType.LPUTF8Str)] string? path, int options);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int espeak_SetVoiceByName([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr espeak_TextToPhonemesWithTerminator(
        ref IntPtr textptr, int textmode, int phonememode, out int terminator);
}
