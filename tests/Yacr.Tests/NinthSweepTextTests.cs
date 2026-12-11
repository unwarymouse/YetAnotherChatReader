using Xunit;
using Yacr.Core.Chat;
using Yacr.Core.InlineTags;
using Yacr.Core.Settings;
using Yacr.Core.Soundbites;
using Yacr.Core.Text;

namespace Yacr.Tests;

/// <summary>Regressions from the ninth bug sweep (text and settings).</summary>
public class NinthSweepTextTests
{
    // "Fancy font" text generators write letters and digits from the
    // Mathematical Alphanumeric block, outside the BMP. .NET's [^\w\s]
    // sees each UTF-16 half as a non-word character and removed them all,
    // so two different fancy messages after the same plain word ("lol")
    // normalized alike and the second was skipped as a duplicate. Python's
    // \w keeps them.
    [Theory]
    [InlineData("lol \U0001D4F1\U0001D4EE\U0001D4F5\U0001D4F5\U0001D4F8", "lol \U0001D4F1\U0001D4EE\U0001D4F5\U0001D4F5\U0001D4F8")]
    [InlineData("score \U0001D7CF\U0001D7D0!", "score \U0001D7CF\U0001D7D0")]
    [InlineData("hi \U0001F600 there", "hi there")]   // emoji still go, as in Python
    [InlineData("cafe\u0301!", "cafe")]               // a combining mark is not \w in Python
    [InlineData("x\u001Fy", "x y")]                   // U+001F is \s in Python
    public void Dedup_keeps_letters_and_digits_outside_the_bmp(string input, string expected) =>
        Assert.Equal(expected, Filters.NormalizeForDedup(input));

    // Lone surrogates cannot go through [InlineData]: attribute strings are
    // stored as UTF-8 and come back as U+FFFD.
    [Fact]
    public void Dedup_drops_a_lone_surrogate() =>
        Assert.Equal("ab", Filters.NormalizeForDedup("a\uD800b"));

    [Fact]
    public void Different_fancy_font_messages_are_not_duplicates()
    {
        var pipe = new ChatFilterPipeline(new SettingsStore(Path.Combine(TestDirs.NewTempDir(), "s.json")));
        pipe.RecordSpoken("lol \U0001D4F1\U0001D4EE\U0001D4F5\U0001D4F5\U0001D4F8");   // lol 𝓱𝓮𝓵𝓵𝓸

        Assert.False(pipe.CheckDuplicate("lol \U0001D500\U0001D4F8\U0001D4FB\U0001D4F5\U0001D4ED"));   // lol 𝔀𝓸𝓻𝓵𝓭
        Assert.True(pipe.CheckDuplicate("LOL \U0001D4F1\U0001D4EE\U0001D4F5\U0001D4F5\U0001D4F8!"));
    }

    // Python's \d and int() take any Unicode decimal digit, the
    // mathematical bold ones included, so the reference reads "𝟏𝟎𝟎 subs"
    // as "one hundred subs". .NET's \d only sees UTF-16 units and left
    // those digits for the TTS engine, which cannot read them.
    [Theory]
    [InlineData("\U0001D7CF\U0001D7CE\U0001D7CE subs", "one hundred subs")]
    [InlineData("Assassin\U0001D7D1\U0001D7D1", "Assassin thirty-three")]
    [InlineData("\U0001D7D1rd place", "third place")]
    [InlineData("\U0001D7ED\U0001D7EE", "twelve")]                  // sans-serif bold digits
    [InlineData("\U0001F600 1", "\U0001F600 one")]                  // other surrogate pairs untouched
    public void Normalizer_reads_digits_outside_the_bmp(string input, string expected) =>
        Assert.Equal(expected, TextNormalizer.Normalize(input));

    // The 30-digit anti-spam cap counts code points, like Python's len():
    // 16 bold digits are 32 UTF-16 units but still a 16-digit number.
    [Fact]
    public void Normalizer_digit_cap_counts_code_points()
    {
        Assert.Equal(string.Join(" ", Enumerable.Repeat("one", 16)),
            TextNormalizer.Normalize(string.Concat(Enumerable.Repeat("\U0001D7CF", 16))));
        string tooLong = string.Concat(Enumerable.Repeat("\U0001D7CF", 31));
        Assert.Equal(tooLong, TextNormalizer.Normalize(tooLong));
    }

    [Fact]
    public void Normalizer_keeps_a_lone_surrogate()
    {
        Assert.Equal("a\uD835 one", TextNormalizer.Normalize("a\uD835 1"));
    }

    // A variation selector (U+FE0F, the tail of "➡️") is a combining mark,
    // which .NET's \w counts as a word character, so \b found no word
    // boundary between it and a link typed straight after the emoji. Python
    // sees a boundary there and skips the message as a URL; the port read
    // the link aloud.
    [Theory]
    [InlineData("➡️youtube.com/watch?v=abc")]
    [InlineData("look ➡️https://twitch.tv")]
    [InlineData("❤️www.example.com")]
    [InlineData("\U0001F469‍twitch.tv/someone")]
    [InlineData("café example.com/x")]
    public void Url_right_after_an_emoji_selector_is_found(string text) =>
        Assert.Matches(Filters.UrlRegex(), text);

    [Theory]
    [InlineData("filename.txt")]
    [InlineData("ok.so/")]          // still a URL shape, kept as before
    [InlineData("v1.2/3")]
    public void Url_boundaries_inside_words_are_unchanged(string text)
    {
        // The lookbehind must still refuse to start a match inside a word.
        string input = "x" + text;
        var m = Filters.UrlRegex().Match(input);
        Assert.True(!m.Success || m.Index == 0 || !char.IsLetterOrDigit(input[m.Index - 1]));
    }

    // The other side of Python's \b: a fancy-font letter or a superscript
    // digit is a word character there, so a link glued to one does not
    // start at a boundary. .NET saw a surrogate (or an "other number") and
    // skipped the message as a URL.
    [Theory]
    [InlineData("\U0001D4F1youtube.com/x")]
    [InlineData("\U0001D4F1https://x")]
    [InlineData("\u00B2www.example.com")]
    public void Url_glued_to_a_python_word_character_is_not_found(string text) =>
        Assert.DoesNotMatch(Filters.UrlRegex(), text);

    // Python's template parser reads \g<NAME> with int(NAME), so "\g<00>"
    // is group 0, the whole match, just like "\g<0>". The port accepted only
    // the exact text "0" and dropped the rule as invalid.
    [Theory]
    [InlineData(@"[\g<00>]", "[foo]")]
    [InlineData(@"\g<000>!", "foo!")]
    public void Template_group_zero_may_have_leading_zeros(string template, string expected)
    {
        Assert.True(PythonTemplate.TryParse(template, out var parsed, out var error), error);
        Assert.Equal(expected, parsed!.Expand("foo"));
    }

    [Theory]
    [InlineData(@"\g<01>")]
    [InlineData(@"\g<>")]
    [InlineData(@"\g<0x>")]
    public void Template_other_group_numbers_are_still_errors(string template) =>
        Assert.False(PythonTemplate.TryParse(template, out _, out _));

    // Python's str.split() also splits on the information separators
    // U+001C..U+001F; .NET's whitespace test does not count them, so a
    // message glued with one counted as one word and kept the control
    // character in the spoken text.
    [Fact]
    public void Split_treats_information_separators_as_whitespace()
    {
        Assert.Equal(new[] { "a", "b", "c" }, PyText.Split("a\u001Cb\u001F c"));
        Assert.Equal("a b", PyText.CollapseWhitespace("\u001Ea\u001Db\u001F"));
    }

    // The normalizer's \b is Python's: a superscript digit is a word
    // character (so "lol²" is not an abbreviation) and a combining mark is
    // not (so a struck-through "gg̶" still is). .NET's \b had both the other
    // way round.
    [Theory]
    [InlineData("lol\u00B2", "lol\u00B2")]
    [InlineData("gg\u0336", "G G\u0336")]
    [InlineData("\U0001D4EAgg", "\U0001D4EAgg")]
    [InlineData("Final Fantasy\u001FVII", "Final Fantasy seven")]   // U+001F is \s
    public void Normalizer_word_boundaries_follow_python(string input, string expected) =>
        Assert.Equal(expected, TextNormalizer.Normalize(input));

    [Theory]
    [InlineData("teh\u0336", "the\u0336")]
    [InlineData("\U0001D4EAteh", "\U0001D4EAteh")]
    [InlineData("teh\u00B9", "teh\u00B9")]
    public void Autocorrect_word_boundaries_follow_python(string input, string expected) =>
        Assert.Equal(expected, Autocorrect.Apply(input));

    // Python's int() and float() read any Unicode decimal digit, so a
    // chatter typing with a full-width (IME) or fancy-font keyboard still
    // sets the speed or the pause. The port only took ASCII 0-9.
    [Theory]
    [InlineData("bob \uFF11\uFF15\uFF10", "bob", 150, null)]
    [InlineData("bob \U0001D7CF.\U0001D7D3", "bob", 150, null)]
    [InlineData("bob \u0661\u0662\u0660 \uFF18\uFF10", "bob", 120, 80)]
    [InlineData("bob \uFF11\uFF15\uFF10x", "bob \uFF11\uFF15\uFF10x", null, null)]
    public void Setvoice_numbers_may_use_unicode_digits(string arg, string name, int? speed, int? volume) =>
        Assert.Equal((name, speed, volume), ChatCommandHandler.ParseSetVoiceArgs(arg));

    [Fact]
    public void Directive_numbers_may_use_unicode_digits()
    {
        Assert.Equal(new DelayAction(2), Directives.Dispatch("pause", "\uFF12"));
        Assert.Equal(new SetVolumeAction(0.5), Directives.Dispatch("volume", "\U0001D7D3\U0001D7CE"));
        Assert.True(PyNumber.TryFloat("\u2003\uFF11.\uFF15\u001F", out double f));
        Assert.Equal(1.5, f);
        Assert.False(PyNumber.TryFloat("\uFF11\uFF0E\uFF15", out _));   // a full-width point is not "."
        Assert.False(PyNumber.TryFloat("\uD835", out _));
    }

    // The settings pages cap these at 9999 / 999 / 9999 / 3600, but Core
    // only clamped from below, so an imported or hand-edited larger value
    // stayed in force while the page showed its cap.
    [Fact]
    public void Chat_limits_are_clamped_to_the_settings_page_ranges()
    {
        var settings = new SettingsStore(Path.Combine(TestDirs.NewTempDir(), "s.json"));
        settings.SetInt("chat_word_limit", 50_000);
        settings.SetInt("chat_word_char_limit", 5_000);
        settings.SetInt("chat_min_message_count", 20_000);
        settings.SetInt("chat_soundbite_cooldown", 99_999);

        var pipe = new ChatFilterPipeline(settings);
        Assert.Equal(9999, pipe.WordLimit);
        Assert.Equal(999, pipe.WordCharLimit);
        Assert.Equal(9999, pipe.MinMessageCount);
        var soundbites = new SoundbitesController(settings, TestDirs.NewTempDir());
        Assert.Equal(3600, soundbites.PerUserCooldown);

        pipe.SetWordLimit(int.MaxValue);
        pipe.SetWordCharLimit(1000);
        pipe.SetMinMessageCount(10_000);
        soundbites.SetPerUserCooldown(3601);
        Assert.Equal((9999, 999, 9999, 3600),
            (pipe.WordLimit, pipe.WordCharLimit, pipe.MinMessageCount, soundbites.PerUserCooldown));
        Assert.Equal(9999, settings.GetInt("chat_word_limit", 0));
        Assert.Equal(3600, settings.GetInt("chat_soundbite_cooldown", 0));
    }

    // ---- Follow-up fixes ---------------------------------------------------

    // {Nick} and {NICK} are Python's capitalize() and upper(): full case
    // mappings ("ß" -> "SS", "ﬁ" -> "Fi"), titlecase digraphs ("ǆ" -> "ǅ"),
    // a first letter outside the BMP, Georgian (titlecase is itself) and
    // a final sigma. The port cased the first UTF-16 unit one-to-one.
    [Theory]
    [InlineData("straße", "Straße", "STRASSE")]
    [InlineData("ǆemal", "ǅemal", "ǄEMAL")]
    [InlineData("\U00010428\U0001042F", "\U00010400\U0001042F", "\U00010400\U00010407")]
    [InlineData("ΟΔΥΣΣΕΥΣ", "Οδυσσευς", "ΟΔΥΣΣΕΥΣ")]
    [InlineData("ﬁsh", "Fish", "FISH")]
    [InlineData("ნიკა", "ნიკა", "ᲜᲘᲙᲐ")]
    [InlineData("Aİ", "Ai̇", "Aİ")]
    [InlineData("ŉx", "ʼNx", "ʼNX")]
    [InlineData("@bob", "Bob", "BOB")]
    public void Tts_stinger_casing_follows_python(string nick, string capitalized, string upper) =>
        Assert.Equal($"{nick.TrimStart('@')}|{capitalized}|{upper}",
            IntroStingersController.FormatTtsTemplate("{nick}|{Nick}|{NICK}", nick));

    [Theory]
    [InlineData("Σ", "σ")]
    [InlineData("ΑΣ.", "ας.")]
    [InlineData("ΑΣΑ", "ασα")]
    public void Lower_handles_a_final_sigma(string input, string expected) =>
        Assert.Equal(expected, PyCase.Lower(input));

    [Fact]
    public void Lower_treats_a_lone_surrogate_as_uncased()   // neither cased nor ignorable
    {
        Assert.Equal("a\uD800\u03C3", PyCase.Lower("a\uD800\u03A3"));
        Assert.Equal("\uDC00\uD800", PyCase.Upper("\uDC00\uD800"));
    }

    // emoji.replace_emoji works on a Python str, where a lone surrogate is
    // just a character; EnumerateRunes turned it into U+FFFD.
    [Fact]
    public void Emoji_strip_keeps_a_lone_surrogate()
    {
        Assert.Equal("a\uD800b", EmojiStripper.RemoveEmoji("a\uD800b\U0001F600"));
        Assert.Equal("\uDC00 hi ", EmojiStripper.RemoveEmoji("\uDC00 hi \u2764\uFE0F"));
        Assert.Equal("x \uDBFF", Filters.StripEmoji("x \U0001F600 \uDBFF"));
    }

    // Python reads these with int() and falls back to the default when
    // it raises: "1.0", "NaN" and 0.5 are not integers; "１２" and a
    // 20-digit number are.
    [Fact]
    public void Settings_ints_and_bools_follow_python_int()
    {
        var settings = new SettingsStore(Path.Combine(TestDirs.NewTempDir(), "s.json"));
        settings.ImportJson("""
            {"b_nan": "NaN", "b_half": 0.5, "b_half_str": "0.5", "b_big": "99999999999999999999",
             "b_inf": "inf", "i_float_str": "1.0", "i_exp": "1e3", "i_wide": "１２", "i_under": " 1_000 ",
             "i_number": 35.0}
            """);
        Assert.True(settings.GetBool("b_nan", true));
        Assert.False(settings.GetBool("b_nan", false));
        Assert.False(settings.GetBool("b_half", false));
        Assert.True(settings.GetBool("b_half_str", true));
        Assert.False(settings.GetBool("b_inf", false));
        Assert.True(settings.GetBool("b_big", false));
        Assert.Equal(7, settings.GetInt("i_float_str", 7));
        Assert.Equal(7, settings.GetInt("i_exp", 7));
        Assert.Equal(12, settings.GetInt("i_wide", 7));
        Assert.Equal(1000, settings.GetInt("i_under", 7));
        Assert.Equal(35, settings.GetInt("i_number", 7));
    }

    [Fact]
    public void Custom_voice_numbers_follow_python_int()
    {
        var settings = new SettingsStore(Path.Combine(TestDirs.NewTempDir(), "s.json"));
        settings.ImportJson("""
            {"chat_custom_voices": {
                "a": {"voice_name": "piper:x", "speed": "150.0", "volume": "８０"},
                "b": {"voice_name": "piper:x", "speed": 150.7, "volume": true}}}
            """);
        var voices = settings.LoadCustomVoices();
        Assert.Equal(new CustomVoice("piper:x", 100, 80), voices["a"]);
        Assert.Equal(new CustomVoice("piper:x", 150, 1), voices["b"]);
    }

    // Python's int() has no size limit: an emote range ending past
    // int.MaxValue still clears to the end of the message.
    [Theory]
    [InlineData("abc def", "25:4-99999999999", "abc")]
    [InlineData("abc def", "25:99999999999-99999999999", "abc def")]
    [InlineData("abc def", "25:0-2,4-1_0", "")]
    public void Emote_range_numbers_follow_python_int(string message, string tag, string expected) =>
        Assert.Equal(expected, Filters.StripNativeEmoteRanges(message, tag));

    // str.strip()/split() and \s in Python include U+001C..U+001F.
    [Fact]
    public void Tags_commands_and_urls_treat_information_separators_as_whitespace()
    {
        var parts = TagParser.SplitMessage("hi *\u001Fslow\u001F* there");
        Assert.Equal(new TagSegment(new DirectivePart("slow", "")), parts[1]);
        Assert.Equal(new DelayAction(2), Directives.Dispatch("\u001Fpause", "2\u001F"));
        Assert.False(PresetsController.ValidateBody("\u001F"));
        Assert.Equal("http://x.com", Filters.UrlRegex().Match("see http://x.com\u001Fnext").Value);

        var settings = new SettingsStore(Path.Combine(TestDirs.NewTempDir(), "s.json"));
        settings.SetBool("chat_voice_command_enabled", true);
        var pipe = new ChatFilterPipeline(settings);
        string? status = null;
        var handler = new ChatCommandHandler(pipe,
            new Yacr.Core.Voices.VoiceController(settings, Array.Empty<Yacr.Core.Voices.ITtsEngine>(), TestDirs.NewTempDir()))
        {
            OnStatus = (message, _) => status = message,
        };
        Assert.True(handler.Handle("bob", "\u001F!resetvoice\u001F"));
        Assert.Contains("no custom voice", status);
    }

    // The Python-semantics regexes take a while to build; constructing a
    // pipeline starts that on a worker thread so the first message does
    // not wait for it.
    [Fact]
    public async Task Pipeline_construction_warms_up_the_text_regexes()
    {
        _ = new ChatFilterPipeline(new SettingsStore(Path.Combine(TestDirs.NewTempDir(), "s.json")));
        var warmUp = ChatFilterPipeline.WarmUpTextRegexes();
        await warmUp.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(warmUp.IsCompletedSuccessfully);
        Assert.Same(warmUp, ChatFilterPipeline.WarmUpTextRegexes());
    }
}
