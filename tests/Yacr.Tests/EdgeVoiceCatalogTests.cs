using Xunit;
using Yacr.Audio.Edge;

namespace Yacr.Tests;

public class EdgeVoiceCatalogTests
{
    internal const string SampleJson = """
    [
      {"Name": "x", "ShortName": "en-US-AvaNeural", "Gender": "Female", "Locale": "en-US",
       "FriendlyName": "Microsoft Ava Online (Natural) - English (United States)"},
      {"ShortName": "en-US-GuyNeural", "Gender": "Male", "Locale": "en-US",
       "FriendlyName": "Microsoft Guy Online (Natural) - English (United States)"},
      {"ShortName": "en-GB-SoniaNeural", "Gender": "Female", "Locale": "en-GB",
       "FriendlyName": "Microsoft Sonia Online (Natural) - English (United Kingdom)"},
      {"ShortName": "de-DE-KatjaNeural", "Gender": "Female", "Locale": "de-DE",
       "FriendlyName": "Microsoft Katja Online (Natural) - German (Germany)"},
      {"ShortName": "zh-CN-liaoning-XiaobeiNeural", "Gender": "Female", "Locale": "zh-CN-liaoning", "FriendlyName": "odd"},
      {"ShortName": "iu-Cans-CA-SiqiniqNeural", "Gender": "Female", "Locale": "iu-Cans-CA", "FriendlyName": "n - Inuktitut"},
      {"ShortName": "", "Gender": "Male", "Locale": "en-US"},
      {"Gender": "Male", "Locale": "en-US"},
      "junk"
    ]
    """;

    [Fact]
    public void Parse_keeps_usable_voices_in_server_order()
    {
        var voices = EdgeVoiceCatalog.Parse(SampleJson);

        Assert.Equal(new[]
        {
            "en-US-AvaNeural", "en-US-GuyNeural", "en-GB-SoniaNeural", "de-DE-KatjaNeural", "zh-CN-liaoning-XiaobeiNeural",
        }, voices.Select(v => v.ShortName));          // the Inuktitut name cannot be addressed, as in edge-tts
        Assert.Equal("[Edge] en-US-AvaNeural  (en-US, Female)", voices[0].Label);
        Assert.Equal("English (United States)", voices[0].LocaleName);
        Assert.Equal("zh-CN-liaoning", voices[4].LocaleName);    // no " - " in the friendly name and no such culture
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"a\": 1}")]
    [InlineData("")]
    public void Parse_of_something_else_gives_no_voices(string json)
    {
        Assert.Empty(EdgeVoiceCatalog.Parse(json));
    }

    [Fact]
    public void Locales_are_counted_and_sorted_by_name()
    {
        var locales = EdgeVoiceCatalog.Locales(EdgeVoiceCatalog.Parse(SampleJson));

        Assert.Equal(new[]
        {
            new EdgeLocale("en-GB", "English (United Kingdom)", 1), new EdgeLocale("en-US", "English (United States)", 2),
            new EdgeLocale("de-DE", "German (Germany)", 1), new EdgeLocale("zh-CN-liaoning", "zh-CN-liaoning", 1),
        }, locales);
    }

    [Theory]
    [InlineData("en-US", new[] { "en-US" })]
    [InlineData("EN-us", new[] { "en-US" })]
    [InlineData("en-AU", new[] { "en-US", "en-GB" })]          // no exact match: every locale of the language
    [InlineData("de", new[] { "de-DE" })]
    [InlineData("fr-FR", new[] { "en-US" })]                   // nothing of that language: English (US)
    [InlineData("", new[] { "en-US" })]
    public void Default_locales_follow_the_system_language(string culture, string[] expected)
    {
        var available = new[] { "en-US", "en-GB", "de-DE", "zh-CN-liaoning" };

        Assert.Equal(expected, EdgeVoiceCatalog.DefaultLocales(available, culture));
    }

    [Fact]
    public void Default_locales_without_english_fall_back_to_everything()
    {
        Assert.Equal(new[] { "de-DE", "ja-JP" }, EdgeVoiceCatalog.DefaultLocales(new[] { "de-DE", "ja-JP" }, "fr-FR"));
        Assert.Empty(EdgeVoiceCatalog.DefaultLocales(Array.Empty<string>(), "en-US"));
    }
}
