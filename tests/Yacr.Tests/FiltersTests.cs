using Xunit;
using Yacr.Core.Chat;
using Yacr.Core.InlineTags;
using Yacr.Core.Text;

namespace Yacr.Tests;

public class FiltersTests
{
    [Fact]
    public void StripEmoji_matches_python() =>
        GoldenData.CheckPairs("strip_emoji", Filters.StripEmoji);

    [Fact]
    public void NormalizeForDedup_matches_python() =>
        GoldenData.CheckPairs("dedup", Filters.NormalizeForDedup);

    [Fact]
    public void StripTags_matches_python() =>
        GoldenData.CheckPairs("strip_tags", TagSyntax.StripTags);

    [Fact]
    public void HasRepetitiveWords_matches_python()
    {
        foreach (var pair in GoldenData.Chat.GetProperty("repetitive").EnumerateArray())
            Assert.True(pair[1].GetBoolean() == Filters.HasRepetitiveWords(pair[0].GetString()!),
                GoldenData.Show(pair[0].GetString()!));
    }

    [Fact]
    public void UrlRegex_matches_python()
    {
        foreach (var pair in GoldenData.Chat.GetProperty("url").EnumerateArray())
            Assert.True(pair[1].GetBoolean() == Filters.UrlRegex().IsMatch(pair[0].GetString()!),
                GoldenData.Show(pair[0].GetString()!));
    }

    [Fact]
    public void StripNativeEmoteRanges_matches_python()
    {
        foreach (var c in GoldenData.Chat.GetProperty("native_emotes").EnumerateArray())
            Assert.Equal(c[2].GetString(), Filters.StripNativeEmoteRanges(c[0].GetString()!, c[1].GetString()!));
    }

    [Fact]
    public void Native_emote_ranges_count_code_points_not_utf16_units()
    {
        // Twitch indexes by code point: the emoji is one position, so the
        // emote "Kappa" sits at 2-6.
        Assert.Equal("\U0001F525 hi", Filters.StripNativeEmoteRanges("\U0001F525 Kappa hi", "25:2-6"));
    }

    [Fact]
    public void Swears_contains_the_python_list()
    {
        Assert.Equal(76, Filters.Swears.Count);
        Assert.Contains("bullshit", Filters.Swears);
    }

    [Fact]
    public void PyText_helpers_behave_like_python()
    {
        Assert.Equal(new[] { "a", "b", "c" }, PyText.Split("  a\tb\u00A0\u3000c \n"));
        Assert.Equal("a b", PyText.CollapseWhitespace("  a   b "));
        Assert.True(PyText.IsUpper("HELLO"));
        Assert.True(PyText.IsUpper("HI-5!"));
        Assert.False(PyText.IsUpper("Hello"));
        Assert.False(PyText.IsUpper("123"));     // no cased characters
        Assert.False(PyText.IsUpper(""));
        Assert.Equal(2, PyText.Length("a\U0001F525"));
        Assert.Equal(2, PyText.Count("a...b......c", "...") - 1);
        Assert.Equal(0, PyText.Count("abc", ""));
    }

    [Fact]
    public void ApplyWithTagsPreserved_hides_tags_from_the_transform()
    {
        string seen = "";
        string result = TagSyntax.ApplyWithTagsPreserved(
            "say *voice:deckard cain* voice *fart*",
            body => { seen = body; return body.Replace("voice", "X"); });

        Assert.Equal("say \u0001 voice \u0001", seen);
        Assert.Equal("say *voice:deckard cain* X *fart*", result);
    }

    [Fact]
    public void Restore_skips_tags_whose_placeholder_was_removed()
    {
        var stashed = new List<string>();
        string body = TagSyntax.Stash("*a* mid *b*", stashed);

        Assert.Equal("\u0001 mid \u0001", body);
        Assert.Equal("*a* mid", TagSyntax.Restore("\u0001 mid", stashed));
    }
}
