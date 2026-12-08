using Xunit;
using Yacr.Audio.Piper;

namespace Yacr.Tests;

public class PhonemeIdsTests
{
    private static readonly Dictionary<string, long[]> Map = new()
    {
        ["_"] = new long[] { 0 }, ["^"] = new long[] { 1 }, ["$"] = new long[] { 2 },
        ["a"] = new long[] { 14 }, ["b"] = new long[] { 15 },
    };

    [Fact]
    public void Ids_are_bos_pad_then_phoneme_pad_pairs_then_eos()
    {
        var ids = PhonemeIds.ToIds(new[] { "a", "b" }, Map);

        Assert.Equal(new long[] { 1, 0, 14, 0, 15, 0, 2 }, ids);
    }

    [Fact]
    public void Unknown_phonemes_are_skipped()
    {
        var ids = PhonemeIds.ToIds(new[] { "a", "?", "b" }, Map);

        Assert.Equal(new long[] { 1, 0, 14, 0, 15, 0, 2 }, ids);
    }
}
