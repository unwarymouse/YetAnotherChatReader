namespace Yacr.Audio.Piper;

/// <summary>Port of piper's <c>phonemes_to_ids</c> (piper-tts 1.4.2,
/// OHF-Voice/piper1-gpl, GPL-3.0; see THIRD-PARTY-NOTICES.md).</summary>
public static class PhonemeIds
{
    public const string Pad = "_";
    public const string Bos = "^";
    public const string Eos = "$";

    public static long[] ToIds(IEnumerable<string> phonemes, IReadOnlyDictionary<string, long[]> idMap)
    {
        var ids = new List<long>();
        ids.AddRange(idMap[Bos]);
        ids.AddRange(idMap[Pad]);
        foreach (var phoneme in phonemes)
        {
            if (!idMap.TryGetValue(phoneme, out var mapped)) continue;   // missing phoneme: skip
            ids.AddRange(mapped);
            ids.AddRange(idMap[Pad]);
        }
        ids.AddRange(idMap[Eos]);
        return ids.ToArray();
    }
}
