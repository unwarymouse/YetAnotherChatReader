using Xunit;
using Yacr.Audio.Effects;
using Yacr.Core;
using Yacr.Core.InlineTags;
using Yacr.Core.Text;

namespace Yacr.Tests;

/// <summary>Regressions from the fourth bug sweep.</summary>
public class FourthSweepTests
{
    [Theory]
    [InlineData("thx", "T H X")]
    [InlineData("nvm", "N V M")]
    [InlineData("World War II", "World War two")]
    [InlineData("1,000 viewers", "one thousand viewers")]
    [InlineData("3.05", "three point zero five")]
    [InlineData("Price is 3.50.", "Price is three point five zero .")]
    [InlineData("I have 1,000, you 2,000", "I have one thousand , you two thousand")]
    [InlineData("1,000.5", "one thousand point five")]
    [InlineData("v1.2.3", "v one . two . three")]
    public void Normalizer_reads_abbreviations_and_numbers_whole(string input, string expected) =>
        Assert.Equal(expected, TextNormalizer.Normalize(input));

    [Fact]
    public void Stacked_pitch_shifts_stay_in_a_playable_rate_range()
    {
        var clip = new AudioClip(new float[100], 24000);

        var low = AudioEffects.ApplyAll(Enumerable.Repeat("pitch_demon", 20), clip);
        var high = AudioEffects.ApplyAll(Enumerable.Repeat("pitch_chipmunk", 20), clip);

        Assert.True(low.SampleRate >= 4000, $"rate {low.SampleRate}");
        Assert.True(high.SampleRate <= 192000, $"rate {high.SampleRate}");
    }

    [Fact]
    public void A_preset_body_with_a_newline_is_rejected()
    {
        Assert.False(PresetsController.ValidateBody("voice:bob\nfast"));
        Assert.True(PresetsController.ValidateBody("voice:bob,fast"));
    }

    [Fact]
    public void Math_bold_capitals_count_as_upper_case() =>
        Assert.True(PyText.IsUpper("\U0001D407\U0001D404\U0001D40B\U0001D40B\U0001D40E"));
}
