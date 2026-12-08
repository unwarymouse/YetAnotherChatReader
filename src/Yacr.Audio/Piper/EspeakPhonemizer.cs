using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Yacr.Audio.Piper;

/// <summary>Text to IPA phonemes grouped by sentence. Port of piper's
/// <c>EspeakPhonemizer.phonemize</c> plus the clause loop in
/// <c>espeakbridge.c</c>. espeak-ng keeps global state, so every call is
/// serialized through one lock.</summary>
public static partial class EspeakPhonemizer
{
    // Clause terminator values from espeakbridge.c.
    private const int ClauseTypeSentence = 0x00080000;
    private const int ClausePeriod = 40 | 0x00000000 | 0x00080000;
    private const int ClauseComma = 20 | 0x00001000 | 0x00040000;
    private const int ClauseQuestion = 40 | 0x00002000 | 0x00080000;
    private const int ClauseExclamation = 45 | 0x00003000 | 0x00080000;
    private const int ClauseColon = 30 | 0x00000000 | 0x00040000;
    private const int ClauseSemicolon = 30 | 0x00001000 | 0x00040000;

    private static readonly object Gate = new();
    private static bool _initialized;

    [GeneratedRegex(@"\([^)]+\)")]
    private static partial Regex LangSwitchRegex();

    public static string DataDir => Path.Combine(AppContext.BaseDirectory, "espeak-ng-data");

    public static bool IsInstalled =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "espeak-ng.dll"))
        && File.Exists(Path.Combine(DataDir, "phontab"));

    private static void EnsureInitialized()
    {
        if (_initialized) return;
        if (!IsInstalled)
            throw new InvalidOperationException(
                "espeak-ng is not installed beside the application (espeak-ng.dll + espeak-ng-data).");
        int rate = EspeakNative.espeak_Initialize(EspeakNative.AudioOutputSynchronous, 0, DataDir,
            EspeakNative.InitializeDontExit);    // fail with an error, not exit(1) on bad data
        if (rate < 0)
            throw new InvalidOperationException("Failed to initialize espeak-ng.");
        _initialized = true;
    }

    /// <summary>Returns one list per sentence; each element is a single
    /// Unicode code point (NFD-decomposed), punctuation included.</summary>
    public static List<List<string>> Phonemize(string voice, string text)
    {
        lock (Gate)
        {
            EnsureInitialized();
            if (EspeakNative.espeak_SetVoiceByName(voice) != 0)
                throw new InvalidOperationException($"espeak-ng voice not found: {voice}");

            var all = new List<List<string>>();
            var sentence = new List<string>();

            byte[] utf8 = Encoding.UTF8.GetBytes(text.Replace("\0", "") + "\0");
            var handle = GCHandle.Alloc(utf8, GCHandleType.Pinned);
            try
            {
                IntPtr ptr = handle.AddrOfPinnedObject();
                while (ptr != IntPtr.Zero)
                {
                    IntPtr result = EspeakNative.espeak_TextToPhonemesWithTerminator(
                        ref ptr, EspeakNative.CharsAuto, EspeakNative.PhonemesIpa, out int terminator);
                    string phonemes = result == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(result) ?? "";

                    // Drop (lang) switch flags around foreign words.
                    phonemes = LangSwitchRegex().Replace(phonemes, "");

                    string terminatorStr = (terminator & 0x000FFFFF) switch
                    {
                        ClausePeriod => ".",
                        ClauseQuestion => "?",
                        ClauseExclamation => "!",
                        ClauseComma => ",",
                        ClauseColon => ":",
                        ClauseSemicolon => ";",
                        _ => "",
                    };
                    phonemes += terminatorStr;
                    if (terminatorStr is "," or ":" or ";")
                        phonemes += " ";   // not a sentence boundary

                    foreach (var rune in phonemes.Normalize(NormalizationForm.FormD).EnumerateRunes())
                        sentence.Add(rune.ToString());

                    if ((terminator & ClauseTypeSentence) == ClauseTypeSentence)
                    {
                        all.Add(sentence);
                        sentence = new List<string>();
                    }
                }
            }
            finally
            {
                handle.Free();
            }

            if (sentence.Count > 0) all.Add(sentence);
            return all;
        }
    }
}
