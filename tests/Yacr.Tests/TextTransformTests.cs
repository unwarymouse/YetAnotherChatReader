using System.Numerics;
using Xunit;
using Yacr.Core.Text;

namespace Yacr.Tests;

public class TextTransformTests
{
    [Fact]
    public void Normalize_matches_python() =>
        GoldenData.CheckPairs("normalize", TextNormalizer.Normalize);

    [Fact]
    public void Autocorrect_matches_python() =>
        GoldenData.CheckPairs("autocorrect", Autocorrect.Apply);

    [Fact]
    public void Pronunciation_matches_python()
    {
        var failures = new List<string>();
        foreach (var c in GoldenData.Chat.GetProperty("pronunciation").EnumerateArray())
        {
            var extra = c.GetProperty("extra").EnumerateArray()
                .Select(p => (p[0].GetString()!, p[1].GetString()!)).ToList();
            string text = c.GetProperty("text").GetString()!;
            string expected = c.GetProperty("out").GetString()!;
            string actual = Pronunciation.Apply(text, extra, c.GetProperty("builtins").GetBoolean());
            if (actual != expected)
                failures.Add($"{GoldenData.Show(text)} => {GoldenData.Show(actual)}, expected {GoldenData.Show(expected)}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Theory]
    [InlineData("0", "zero")]
    [InlineData("-7", "negative seven")]
    [InlineData("19", "nineteen")]
    [InlineData("40", "forty")]
    [InlineData("999", "nine hundred ninety-nine")]
    [InlineData("1000000000000", "one trillion")]
    public void NumberToWords_basics(string n, string words)
    {
        Assert.Equal(words, TextNormalizer.NumberToWords(BigInteger.Parse(n)));
    }

    [Theory]
    [InlineData(1, "first")]
    [InlineData(20, "twentieth")]
    [InlineData(121, "one hundred twenty-first")]
    [InlineData(1000, "one thousandth")]
    public void OrdinalToWords_basics(int n, string words)
    {
        Assert.Equal(words, TextNormalizer.OrdinalToWords(n));
    }

    [Fact]
    public void Pronunciation_with_nothing_to_apply_returns_input()
    {
        Assert.Equal("github", Pronunciation.Apply("github", Array.Empty<(string, string)>(), includeBuiltins: false));
    }
}
