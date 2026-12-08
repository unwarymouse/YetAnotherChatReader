using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Yacr.App.Controls;
using Yacr.Audio.Chat;
using Yacr.Core.Chat;

namespace Yacr.App.Dialogs;

/// <summary>A list with a button row underneath: the shape shared by
/// most Chat Settings sections.</summary>
internal sealed class ListPage : DockPanel
{
    public ListPage(string? hint, string? tip, params Button[] buttons)
    {
        var row = Ui.Row(buttons.Cast<UIElement>().ToArray());
        row.Margin = new Thickness(0, 8, 0, 0);
        SetDock(row, Dock.Bottom);
        Children.Add(row);
        if (hint != null)
        {
            var hintBlock = Ui.Hint(hint);
            SetDock(hintBlock, Dock.Top);
            Children.Add(hintBlock);
        }
        List.ToolTip = tip;
        Children.Add(List);
    }

    public ListBox List { get; } = new() { SelectionMode = SelectionMode.Extended };

    /// <summary>Put <paramref name="element"/> above the list.</summary>
    public void AddTop(FrameworkElement element)
    {
        SetDock(element, Dock.Top);
        Children.Insert(Children.Count - 1, element);     // the list stays last so it fills
    }

    public void SetItems(IEnumerable<string> items)
    {
        List.Items.Clear();
        foreach (var text in items) Add(text);
    }

    public void Add(string text) => List.Items.Add(new ListBoxItem { Content = text });

    /// <summary>Selected row numbers, highest first (safe to remove in order).</summary>
    public List<int> SelectedRowsDescending() =>
        List.SelectedItems.Cast<object>().Select(item => List.Items.IndexOf(item))
            .Where(i => i >= 0).Distinct().OrderByDescending(i => i).ToList();

    public int FirstSelectedRow() =>
        List.SelectedItems.Count == 0 ? -1 : List.Items.IndexOf(List.SelectedItems[0]!);
}

/// <summary>Builders for each Chat Settings section.</summary>
internal static partial class ChatSettingsPages
{
    private static string PairText((string, string) pair) => $"{pair.Item1}  ->  {pair.Item2}";

    private static bool? Ask(Window dialog, Window owner)
    {
        dialog.Owner = owner;
        return dialog.ShowDialog();
    }

    // ---- Filters ---------------------------------------------------------

    public static FrameworkElement Filters(ChatSettingsDialog dialog)
    {
        var cf = dialog.Services.ChatFilter;
        const string wordLimitTip =
            "Chat lines with more words than this are skipped from TTS. Inline tags " +
            "(*name*, *voice:bob*, etc.) don't count toward the word total.";
        const string charLimitTip =
            "Drops individual words longer than this many characters from TTS while the rest of the " +
            "line still gets spoken. Handy for obnoxious long words, URL fragments, or 'asdfghjkl' spam.\n" +
            "0 = disabled.\n\nInline tags are exempt -- a *voice:bosmer* (15 chars) won't get dropped " +
            "even with this set to 8.";

        var wordLimit = new IntBox(1, 9999, cf.WordLimit) { ToolTip = wordLimitTip };
        wordLimit.ValueChanged += cf.SetWordLimit;
        var charLimit = new IntBox(0, 999, cf.WordCharLimit) { ToolTip = charLimitTip };
        charLimit.ValueChanged += cf.SetWordCharLimit;

        var page = new StackPanel();
        page.Children.Add(Ui.Check("Skip messages containing links", cf.SkipUrls, cf.SetSkipUrls,
            "Skip chat lines that contain a link (http(s)://, www., or bare domain.tld/path). " +
            "Keeps the chat log unchanged; only affects TTS."));
        page.Children.Add(Ui.Row(Ui.Lbl("Word Count Limit:", wordLimitTip), wordLimit));
        page.Children.Add(Ui.Row(Ui.Lbl("Skip words longer than:", charLimitTip), charLimit,
            new TextBlock { Text = "characters", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) }));
        page.Children.Add(Ui.Check("Filter Common Profanity", cf.FilterSwears, cf.SetFilterSwears,
            "Strips a built-in list of common English profanities from spoken text (the chat log keeps " +
            "them). On by default; untick to let the TTS reader speak every word."));
        page.Children.Add(Ui.Check("Simple Repetitive Word Filter", cf.FilterRepetitive, cf.SetFilterRepetitive,
            "Skips messages where the same word is repeated 4+ times in a row (e.g. 'meow meow meow meow meow')."));
        page.Children.Add(Ui.Check("Skip recently-spoken duplicates", cf.SkipDuplicates, cf.SetSkipDuplicates,
            "Skips messages whose text matches one of the last 20 spoken (case-insensitive, " +
            "punctuation-agnostic). Kills 'hi!' / 'hi!!' spam."));
        page.Children.Add(Ui.Check("Skip reading emoji", cf.SkipEmoji, cf.SetSkipEmoji,
            "Strips emoji characters from spoken text. If a message is nothing but emoji, it's skipped " +
            "entirely. The chat log still shows the originals."));
        return page;
    }

    // ---- Emotes ----------------------------------------------------------

    public static FrameworkElement Emotes(ChatSettingsDialog dialog)
    {
        var cf = dialog.Services.ChatFilter;
        const string shared = "Emote codes are removed from TTS only; the chat log keeps them.";

        var page = new StackPanel();
        page.Children.Add(Ui.Check("Filter native emotes (Twitch emotes, YouTube channel emoji)", cf.FilterNative,
            cf.SetFilterNative, "Strip Twitch's built-in emote codes (using the IRC @emotes= tag) and YouTube channel emoji such as :name:. " + shared));
        page.Children.Add(Ui.Check("Filter FrankerFaceZ global emotes", cf.FilterFfz, cf.SetFilterFfz,
            "Strip FrankerFaceZ global emote codes (fetched on connect / via Refresh emotes). " + shared));
        page.Children.Add(Ui.Check("Filter BetterTTV global emotes", cf.FilterBttv, cf.SetFilterBttv,
            "Strip BetterTTV global emote codes (fetched on connect / via Refresh emotes). " + shared));
        page.Children.Add(Ui.Check("Filter 7TV global emotes", cf.Filter7Tv, cf.SetFilter7Tv,
            "Strip 7TV global emote codes (fetched on connect / via Refresh emotes). " + shared));

        dialog.EmoteStatusLabel.Text = dialog.Services.Chat.EmoteStatus;
        var row = Ui.Row(Ui.Btn("Refresh emotes", dialog.Services.Chat.RefreshEmotes), dialog.EmoteStatusLabel);
        row.Margin = new Thickness(0, 8, 0, 0);
        page.Children.Add(row);
        return page;
    }

    // ---- Blocked words ---------------------------------------------------

    public static FrameworkElement Blocked(ChatSettingsDialog dialog)
    {
        var cf = dialog.Services.ChatFilter;
        ListPage page = null!;

        void OnAdd()
        {
            var input = new InputDialog("Add blocked word", "Word or phrase:");
            if (Ask(input, dialog) != true) return;
            string word = input.Value.Trim();
            if (word.Length == 0) return;
            if (cf.BlockedWords.Any(w => w.ToLowerInvariant() == word.ToLowerInvariant()))
            {
                Warn(dialog, "Already blocked", $"'{word}' is already on the blocked list.");
                return;
            }
            cf.BlockedWords.Add(word);
            cf.SaveBlockedWords();
            page.Add(word);
        }

        void OnRemove()
        {
            foreach (int row in page.SelectedRowsDescending())
            {
                string text = (string)((ListBoxItem)page.List.Items[row]!).Content;
                page.List.Items.RemoveAt(row);
                cf.BlockedWords.Remove(text);
            }
            cf.SaveBlockedWords();
        }

        page = new ListPage(null,
            "Words in this list are stripped from chat lines before TTS (case-insensitive whole-word " +
            "match). The chat log keeps them.",
            Ui.Btn("Add...", OnAdd), Ui.Btn("Remove selected", OnRemove));
        page.SetItems(cf.BlockedWords);
        dialog.BlockedPage = page;
        return page;
    }

    // ---- Pair lists: Replace name, Replaced words, Pronunciation ---------

    public sealed record PairKind(
        string AddButton, string? Hint, string Tip, string AddTitle, string EditTitle,
        string FindLabel, string FindHint, string ReplaceLabel, string ReplaceHint);

    public static readonly PairKind ReplacedWords = new(
        "Add replacer", null,
        "Each entry replaces the left word with the right word in spoken text (case-insensitive " +
        "whole-word match).\n\nE.g. \"cool\" -> \"lame\" turns \"that was cool, I like it\" into " +
        "\"that was lame, I like it\".",
        "Add replacer", "Edit replacer", "Word to replace:", "e.g. cool", "Replacement word:", "e.g. lame");

    public static readonly PairKind ReplaceName = new(
        "Add", null,
        "Each entry changes how TTS pronounces a chatter's NAME.\n\nE.g. \"unwarymouse\" -> \"Mouse\" " +
        "makes TTS say \"Mouse says hi\" when user unwarymouse posts \"hi\". Only the spoken prefix is " +
        "affected -- the chat log and the message body stay unchanged.",
        "Change Name", "Change Name", "Name:", "e.g. unwarymouse", "Replacement", "e.g. Claude");

    public static readonly PairKind PronunciationKind = new(
        "Add pronunciation",
        "Phonetic overrides for words your TTS voices mispronounce. Whole-word, case-insensitive; " +
        "multi-word entries allowed. These always apply and take precedence over the built-in " +
        "dictionary (toggled on the Other page).",
        "Each entry rewrites the left word to the right phonetic spelling just before synthesis -- " +
        "the LAST step in the pipeline, after text normalization, so entries can target normalized " +
        "forms.\n\nExamples:\n  dagoth      ->  dah goth\n  vivec       ->  vee vek\n" +
        "  dark souls  ->  dahk soles\n\nEntries with the same word as a built-in (github, nginx, ...) " +
        "override the built-in value. Inline tags like *voice:bob* are never touched.",
        "Add pronunciation", "Edit pronunciation", "Word:", "e.g. dagoth", "Spoken as:", "e.g. dah goth");

    public static FrameworkElement PairList(ChatSettingsDialog dialog, PairKind kind,
        List<(string, string)> items, Action save)
    {
        ListPage page = null!;

        PairDialog NewDialog(string title, string find = "", string replace = "") => new(
            title, find, replace, kind.FindLabel, kind.FindHint, kind.ReplaceLabel, kind.ReplaceHint);

        bool Exists(string find, int except = -1)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (i != except && items[i].Item1.ToLowerInvariant() == find.ToLowerInvariant()) return true;
            }
            return false;
        }

        void OnAdd()
        {
            var entry = NewDialog(kind.AddTitle);
            if (Ask(entry, dialog) != true) return;
            var (find, replace) = entry.Values;
            if (find.Length == 0) return;
            if (Exists(find))
            {
                Warn(dialog, "Duplicate entry",
                    $"'{find}' already has an entry. Edit that entry instead.");
                return;
            }
            items.Add((find, replace));
            save();
            page.Add(PairText((find, replace)));
        }

        void OnEdit()
        {
            int row = page.FirstSelectedRow();
            if (row < 0 || row >= items.Count) return;
            var (oldFind, oldReplace) = items[row];
            var entry = NewDialog(kind.EditTitle, oldFind, oldReplace);
            if (Ask(entry, dialog) != true) return;
            var (find, replace) = entry.Values;
            if (find.Length == 0) return;
            if (find.ToLowerInvariant() != oldFind.ToLowerInvariant() && Exists(find, row))
            {
                Warn(dialog, "Duplicate entry",
                    $"'{find}' already has an entry. Edit that entry instead.");
                return;
            }
            items[row] = (find, replace);
            save();
            ((ListBoxItem)page.List.Items[row]!).Content = PairText((find, replace));
        }

        void OnRemove()
        {
            foreach (int row in page.SelectedRowsDescending())
            {
                page.List.Items.RemoveAt(row);
                if (row < items.Count) items.RemoveAt(row);
            }
            save();
        }

        page = new ListPage(kind.Hint, kind.Tip,
            Ui.Btn(kind.AddButton, OnAdd), Ui.Btn("Edit selected", OnEdit), Ui.Btn("Remove selected", OnRemove));
        page.SetItems(items.Select(PairText));
        return page;
    }

    // ---- Custom voices ---------------------------------------------------

    public static FrameworkElement CustomVoices(ChatSettingsDialog dialog)
    {
        var services = dialog.Services;
        var cf = services.ChatFilter;
        ListPage page = null!;

        List<string> SortedNicks() => cf.CustomVoices.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

        void Populate()
        {
            // Two voice files can share an id (same name in two subfolders).
            var labels = new Dictionary<string, string>();
            foreach (var v in services.Voices.Voices) labels.TryAdd(v.FullId, v.Label);
            page.SetItems(SortedNicks().Select(nick =>
            {
                var info = cf.CustomVoices[nick];
                string label = labels.GetValueOrDefault(info.VoiceName, info.VoiceName);
                return $"{nick}  ->  {label}  @ {info.Speed}% speed, {info.Volume}% vol";
            }));
        }

        void OnAdd()
        {
            var (speed, volume) = dialog.TtsDefaults();
            var entry = new AddCustomVoiceDialog(services, speed, volume);
            if (Ask(entry, dialog) != true) return;
            var v = entry.Values;
            if (v.Nick.Length == 0 || v.VoiceName.Length == 0) return;
            if (cf.CustomVoices.ContainsKey(v.Nick) && MessageBox.Show(dialog,
                    $"{v.Nick} already has a custom voice. Replace it?", "Replace custom voice",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            cf.CustomVoices[v.Nick] = new CustomVoice(v.VoiceName, v.Speed, v.Volume);
            cf.SaveCustomVoices();
            Populate();
        }

        void OnEdit()
        {
            int row = page.FirstSelectedRow();
            var nicks = SortedNicks();
            if (row < 0 || row >= nicks.Count) return;
            string nick = nicks[row];
            var info = cf.CustomVoices[nick];
            var (speed, volume) = dialog.TtsDefaults();
            var entry = new AddCustomVoiceDialog(services, speed, volume, nick, info.VoiceName,
                info.Speed, info.Volume, lockNick: true);
            if (Ask(entry, dialog) != true) return;
            var v = entry.Values;
            if (v.VoiceName.Length == 0) return;
            cf.CustomVoices[nick] = new CustomVoice(v.VoiceName, v.Speed, v.Volume);
            cf.SaveCustomVoices();
            Populate();
        }

        void OnRemove()
        {
            var nicks = SortedNicks();
            foreach (int row in page.SelectedRowsDescending())
            {
                if (row < nicks.Count) cf.CustomVoices.Remove(nicks[row]);
            }
            cf.SaveCustomVoices();
            Populate();
        }

        page = new ListPage(null,
            "Assign a specific voice (plus speed/volume) to an individual chatter. Other chatters use " +
            "the Main Voice from the TTS tab.",
            Ui.Btn("Add custom voice for user", OnAdd), Ui.Btn("Edit", OnEdit), Ui.Btn("Remove", OnRemove));
        page.AddTop(Group("Chat-driven voice setting",
            Ui.Check("Allow chatters to set their voice with !setvoice / !resetvoice", cf.VoiceCommandEnabled,
                cf.SetVoiceCommandEnabled),
            "Lets chatters self-manage their TTS voice via chat commands:\n\n" +
            "  !setvoice <name>                  - pick a voice\n" +
            "  !setvoice <name> <speed>          - + speed\n" +
            "  !setvoice <name> <speed> <volume> - + volume\n" +
            "  !resetvoice                       - drop their entry, use default\n\n" +
            "Speed/volume accept either form:\n" +
            "  bare integer  -- 100 = normal, range 50-200 / 1-100\n" +
            "  decimal x-mult -- 1.0 = normal, e.g. '1.5' = 150%, '0.85' = 85%\n" +
            "Out-of-range numbers are clamped.\n\n" +
            "Voice name matching is forgiving (case-insensitive substring) -- 'lessac', 'jenny', " +
            "'morgan freeman' all work. Trailing numbers are pulled off as speed/volume so multi-word " +
            "voice names still parse cleanly.\n\n" +
            "If the 'setVoice Pool' section has any entries, chatters are restricted to those shorthands " +
            "-- the free-form lookup over every discovered voice is bypassed. Empty pool = legacy behavior " +
            "(any discovered voice).\n\n" +
            "Pair with a Nightbot !listvoices command (or similar) so chatters know what names are " +
            "available. Commands are not spoken; chatters hear their voice change on their next message.\n\n" +
            "OFF by default."));
        Populate();
        dialog.RefreshCustomVoicesAction = Populate;
        return page;
    }

    // ---- Mute ------------------------------------------------------------

    public static FrameworkElement Mute(ChatSettingsDialog dialog)
    {
        var cf = dialog.Services.ChatFilter;
        ListPage page = null!;
        var displayOrder = new List<string>();

        void Refresh()
        {
            cf.PruneExpiredMutes();
            double now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
            displayOrder = cf.MutedUsers.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            page.SetItems(displayOrder.Select(nick =>
            {
                if (cf.MutedUsers[nick] is not { } expiry) return $"{nick}  \u2014  Forever";
                int remaining = Math.Max(0, (int)(expiry - now));
                return $"{nick}  \u2014  {remaining / 60}m {remaining % 60:00}s remaining";
            }));
        }

        void OnAdd()
        {
            var entry = new AddMuteDialog();
            if (Ask(entry, dialog) != true) return;
            var (nick, seconds) = entry.Values;
            if (nick.Length == 0) return;
            cf.Mute(nick, seconds);
            dialog.Services.Chat.StopChatter(nick);
            Refresh();
        }

        void OnRemove()
        {
            foreach (int row in page.SelectedRowsDescending())
            {
                if (row < displayOrder.Count) cf.Unmute(displayOrder[row]);
            }
            Refresh();
        }

        page = new ListPage(null,
            "Muted users have their chat messages skipped from TTS. Timed mutes auto-remove when they expire.",
            Ui.Btn("Add muted user", OnAdd), Ui.Btn("Remove selected", OnRemove));
        Refresh();

        // Keep the countdowns moving while the dialog is open, without
        // disturbing a selection the user is making.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timer.Tick += (_, _) =>
        {
            if (page.List.SelectedItems.Count == 0) Refresh();
        };
        timer.Start();
        dialog.Closed += (_, _) => timer.Stop();
        return page;
    }

    // ---- Other -----------------------------------------------------------

    public static FrameworkElement Other(ChatSettingsDialog dialog)
    {
        var services = dialog.Services;
        var cf = services.ChatFilter;
        const string firstTimeTip =
            "0 = disabled (everyone speaks). Set to N to require each chatter to send N messages before " +
            "their text gets TTS'd. Counter resets when the app closes.";
        const string delayTip =
            "0 = read at once. Otherwise each chat message waits this many seconds before it is read " +
            "(and before its chat command runs), so moderators have time to delete it. Messages still " +
            "appear in the chat log straight away.";
        const string hotkeyTip =
            "Click here and press a key combo to capture it (e.g. F8 or Ctrl+F8). When pressed, the " +
            "currently-playing speech is skipped and the queue moves on to the next item.\n\n" +
            "This is a GLOBAL hotkey -- it works while you're in-game with this app unfocused. The key " +
            "is reserved for this app while it runs, so pick one your game does not use. F-keys are " +
            "the safest choice.\n\nUse the Clear button to disable the hotkey.";

        var firstTime = new IntBox(0, 9999, cf.MinMessageCount) { ToolTip = firstTimeTip };
        firstTime.ValueChanged += cf.SetMinMessageCount;

        var hotkey = new HotkeyBox { ToolTip = hotkeyTip, HotkeyText = services.Settings.GetStr("skip_hotkey", "") };
        hotkey.HotkeyChanged += text =>
        {
            // Saved only once it works, so a key another program holds is
            // not retried (and failed) at every start.
            if (dialog.ApplySkipHotkey(text)) services.Settings.SetStr("skip_hotkey", text);
            else hotkey.HotkeyText = services.Settings.GetStr("skip_hotkey", "");
        };

        var page = new StackPanel();
        page.Children.Add(Ui.Row(
            Ui.Lbl("First time chatter skipped before speaking lines:", firstTimeTip), firstTime));
        var delay = new IntBox(0, ChatCoordinator.MaxSpeechDelaySeconds, services.Chat.SpeechDelaySeconds)
            { ToolTip = delayTip };
        delay.ValueChanged += services.Chat.SetSpeechDelaySeconds;
        page.Children.Add(Ui.Row(Ui.Lbl("Wait before reading chat messages (seconds):", delayTip), delay));
        page.Children.Add(Ui.Check("Don't read messages deleted by moderators",
            services.Chat.SkipDeletedMessages, services.Chat.SetSkipDeletedMessages,
            "When a moderator deletes a message, or times out or bans a chatter, on Twitch or YouTube, " +
            "the app drops those messages from its reading queue and stops one that is being read.\n\n" +
            "Messages are read within a second or two, so a moderator is rarely that fast: pair this " +
            "with the wait above to give them time.\n\nThe chat log notes each removal either way."));
        page.Children.Add(Ui.Check("Treat a YouTube handle that matches a Twitch name as the same chatter",
            services.Chat.ShareNamesAcrossPlatforms, services.Chat.SetShareNamesAcrossPlatforms,
            "On: YouTube @bob and Twitch bob share one custom voice, mute, name replacement and intro " +
            "stinger, and either can change the other's voice with chat commands.\n\nOff (safer: anyone " +
            "can pick any YouTube handle): YouTube chatters are kept apart and appear as @bob in the log " +
            "and in Chat Settings.\n\nThe name is said without the @ either way."));
        page.Children.Add(Ui.Check("Expand abbreviations, slang, and numbers before speaking",
            cf.NormalizeText, cf.SetNormalizeText,
            "Helps TTS engines pronounce chat naturally. Applies to both the chatter's name and their " +
            "message body.\n\nExamples:\n  tts          ->  T T S\n  gg wp        ->  G G W P\n" +
            "  Assassin33   ->  Assassin thirty-three\n  2024         ->  two thousand twenty-four\n" +
            "  3rd          ->  third\n  GTA V        ->  GTA five (Roman numerals after a capitalized " +
            "word: Rocky IV, World War II)\n\nUser-defined word/name replacements are applied first and " +
            "take precedence over built-in expansions."));
        page.Children.Add(Ui.Check("Apply built-in pronunciation dictionary",
            cf.UsePronunciation, cf.SetUsePronunciation,
            "Phonetic spelling for proper nouns and tech terms TTS engines routinely mispronounce. " +
            "Built-in entries cover common brands (GitHub, YouTube, Discord), dev tools (npm, sql, " +
            "kubectl), and gaming/streaming terms (kekw, monkas, pog).\n\nExamples (with this on):\n" +
            "  github       ->  git hub\n  npm          ->  N P M\n  kubectl      ->  cube control\n" +
            "  i18n         ->  internationalization\n\nThis checkbox gates ONLY the built-in " +
            "dictionary. Your own entries on the Pronunciation page always apply (and override " +
            "built-ins on the same word), even with this off.\n\nApplied AFTER text normalization."));
        page.Children.Add(Ui.Check("Auto-fix common chat typos", cf.AutocorrectText, cf.SetAutocorrectText,
            "Fix common typos before TTS so the reader doesn't audibly stumble over them.\n\n" +
            "Examples (with this on):\n  teh          ->  the\n  recieve      ->  receive\n" +
            "  definately   ->  definitely\n  dont         ->  don't\n  gonna        ->  going to\n\n" +
            "Casing is preserved -- ALL CAPS input gives ALL CAPS output, Title-case stays Title-case. " +
            "Inline tags are skipped.\n\nApplied before normalization and pronunciation, so those " +
            "passes operate on the corrected form."));
        foreach (var row in InlineTagRows(dialog)) page.Children.Add(row);
        var hotkeyRow = Ui.Row(Ui.Lbl("Skip-current-speech hotkey:", hotkeyTip), hotkey,
            Ui.Btn("Clear", hotkey.Clear, "Remove the hotkey (disables skip-by-key)."));
        ((FrameworkElement)hotkeyRow.Children[2]).Margin = new Thickness(8, 0, 0, 0);
        hotkeyRow.Margin = new Thickness(0, 8, 0, 6);
        page.Children.Add(hotkeyRow);
        return page;
    }
}
