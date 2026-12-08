using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Yacr.App.Controls;
using Yacr.Core.Soundbites;

namespace Yacr.App.Dialogs;

internal static partial class ChatSettingsPages
{
    private static GroupBox Group(string header, UIElement content, string? tip = null) => new()
    {
        Header = header,
        Content = content,
        ToolTip = tip,
        Margin = new Thickness(0, 0, 0, 8),
    };

    private static void Warn(Window owner, string title, string message) =>
        MessageBox.Show(owner, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    // ---- Soundbites ------------------------------------------------------

    public static FrameworkElement Soundbites(ChatSettingsDialog dialog)
    {
        var services = dialog.Services;
        var sb = services.Soundbites;
        ListPage entries = null!;
        ListPage aliases = null!;

        void RefreshEntries() => entries.SetItems(sb.Entries.Select(e =>
        {
            string missing = File.Exists(Path.Combine(sb.SoundbitesDir, e.FileName)) ? "" : "  (missing)";
            string weight = e.Weight != 1 ? $"  [w={e.Weight}]" : "";
            return $"{e.Name}  ->  {e.FileName}{weight}{missing}";
        }));

        void RefreshAliases()
        {
            var names = sb.Entries.Select(e => e.Name.ToLowerInvariant()).ToHashSet();
            aliases.SetItems(sb.Aliases.Select(a =>
                $"{a.Alias}  ->  {a.Target}{(names.Contains(a.Target.ToLowerInvariant()) ? "" : "  (missing target)")}"));
        }

        void RefreshBoth()
        {
            RefreshEntries();
            RefreshAliases();
        }

        NameFileDialog EntryDialog(string title, SoundbiteEntry? existing) => new(
            title, sb.ListFiles(),
            $"No audio files in the soundbites folder yet.\n\nDrop .wav / .flac / .ogg / .mp3 files into:\n" +
            $"    {sb.SoundbitesDir}\n\nThen re-open this dialog. Multiple entries can point at the same file " +
            "(e.g. 'fart' and 'farts' both -> fart.mp3).",
            "e.g. fart",
            "Name a chatter types to trigger this soundbite. Used for both the inline *name* tag and the " +
            "bare !name command. Case-insensitive. Entries sharing a name form a pool.",
            $"Audio file inside {sb.SoundbitesDir}. Drop more files into that folder and re-open this dialog " +
            "to see them here.",
            existing?.Name ?? "", existing?.FileName ?? "", existing?.Weight ?? 1,
            "Random-pick weight when multiple entries share this name. All-default weights of 1 give uniform " +
            "random picks. To make this entry rarer, pair it with same-named entries weighted higher -- e.g. " +
            "weight 1 here next to two weight-10 entries gives this one a 1-in-21 chance per trigger.",
            name => TagNames.Problem(name, bare: true));

        // A soundbite named like an alias wins the lookup: say the alias goes quiet.
        bool AcceptName(string name)
        {
            var alias = sb.Aliases.FirstOrDefault(a => a.Alias.ToLowerInvariant() == name.ToLowerInvariant());
            if (alias.Alias is null) return true;
            return MessageBox.Show(dialog,
                $"The alias '{alias.Alias}' (-> {alias.Target}) has this name. The soundbite will win, so the " +
                "alias will stop working. Continue?", "Name matches an alias",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
        }

        void OnAdd()
        {
            var entry = EntryDialog("Add soundbite", null);
            if (Ask(entry, dialog) != true) return;
            var v = entry.Values;
            if (v.Name.Length == 0 || v.FileName.Length == 0 || !AcceptName(v.Name)) return;
            sb.Entries.Add(new SoundbiteEntry(v.Name, v.FileName, v.Weight));
            sb.Save();
            RefreshBoth();
        }

        void OnEdit()
        {
            int row = entries.FirstSelectedRow();
            if (row < 0 || row >= sb.Entries.Count) return;
            var entry = EntryDialog("Edit soundbite", sb.Entries[row]);
            if (Ask(entry, dialog) != true) return;
            var v = entry.Values;
            if (v.Name.Length == 0 || v.FileName.Length == 0) return;
            if (!string.Equals(v.Name, sb.Entries[row].Name, StringComparison.OrdinalIgnoreCase) && !AcceptName(v.Name)) return;
            sb.Entries[row] = new SoundbiteEntry(v.Name, v.FileName, v.Weight);
            sb.Save();
            RefreshBoth();
        }

        void OnRemove()
        {
            foreach (int row in entries.SelectedRowsDescending())
            {
                if (row < sb.Entries.Count) sb.Entries.RemoveAt(row);
            }
            sb.Save();
            RefreshBoth();
        }

        void OnPreview()
        {
            int row = entries.FirstSelectedRow();
            if (row < 0 || row >= sb.Entries.Count)
            {
                dialog.Status.Show("Preview: pick a soundbite from the list first.", 3000);
                return;
            }
            var e = sb.Entries[row];
            string path = Path.Combine(sb.SoundbitesDir, e.FileName);
            if (!File.Exists(path))
            {
                dialog.Status.Show(
                    $"Preview: file '{e.FileName}' for soundbite '{e.Name}' is missing from the soundbites folder.", 5000);
                return;
            }
            services.ChatSpeaker.EnqueueSoundbite(path);
            dialog.Status.Show($"Previewing soundbite '{e.Name}' ({e.FileName})...", 3000);
        }

        bool AliasTaken(string alias, int exceptRow = -1)
        {
            for (int i = 0; i < sb.Aliases.Count; i++)
            {
                if (i != exceptRow && sb.Aliases[i].Alias.ToLowerInvariant() == alias.ToLowerInvariant()) return true;
            }
            return false;
        }

        bool AliasShadowsEntry(string alias) =>
            sb.Entries.Any(e => e.Name.ToLowerInvariant() == alias.ToLowerInvariant());

        bool AliasAllowed(string alias, int exceptRow)
        {
            if (AliasTaken(alias, exceptRow))
            {
                Warn(dialog, "Duplicate alias",
                    $"An alias with name '{alias}' already exists. Pick a different name or edit the existing alias.");
                return false;
            }
            if (AliasShadowsEntry(alias))
            {
                Warn(dialog, "Alias would be unreachable",
                    $"A soundbite named '{alias}' already exists. The soundbite always wins the lookup, so this " +
                    "alias would never fire. Pick a different alias name.");
                return false;
            }
            return true;
        }

        void OnAddAlias()
        {
            var entry = new AliasDialog("Add soundbite alias", sb.UniqueNames());
            if (Ask(entry, dialog) != true) return;
            var (alias, target) = entry.Values;
            if (alias.Length == 0 || target.Length == 0 || !AliasAllowed(alias, -1)) return;
            sb.Aliases.Add((alias, target));
            sb.SaveAliases();
            RefreshAliases();
        }

        void OnEditAlias()
        {
            int row = aliases.FirstSelectedRow();
            if (row < 0 || row >= sb.Aliases.Count) return;
            var entry = new AliasDialog("Edit soundbite alias", sb.UniqueNames(), sb.Aliases[row].Alias, sb.Aliases[row].Target);
            if (Ask(entry, dialog) != true) return;
            var (alias, target) = entry.Values;
            if (alias.Length == 0 || target.Length == 0 || !AliasAllowed(alias, row)) return;
            sb.Aliases[row] = (alias, target);
            sb.SaveAliases();
            RefreshAliases();
        }

        void OnRemoveAlias()
        {
            foreach (int row in aliases.SelectedRowsDescending())
            {
                if (row < sb.Aliases.Count) sb.Aliases.RemoveAt(row);
            }
            sb.SaveAliases();
            RefreshAliases();
        }

        entries = new ListPage(null,
            "Each row reads '<name>  ->  <filename>  [w=<weight>]'. The name is what a chatter types; the " +
            "filename is the audio file in the soundbites folder. Multiple rows can share a name -- those " +
            "form a pool that picks one at random per trigger, with the weight biasing the pick.",
            Ui.Btn("Add", OnAdd), Ui.Btn("Edit selected", OnEdit), Ui.Btn("Remove selected", OnRemove),
            Ui.Btn("Preview selected", OnPreview,
                "Play the SPECIFIC selected soundbite file (not a random pick from a same-named pool). " +
                "Queues behind any in-flight chat speech. Works regardless of the 'Allow chat soundbites' gate."));
        aliases = new ListPage(null,
            "Each row reads '<alias>  ->  <soundbite name>'. When a chatter types the alias (in *alias* or " +
            "!alias), it resolves to the target soundbite name first and then rolls a random pick from that " +
            "name's pool. Aliases pointing at non-existent names are tagged '(missing target)'.",
            Ui.Btn("Add", OnAddAlias), Ui.Btn("Edit selected", OnEditAlias), Ui.Btn("Remove selected", OnRemoveAlias));
        RefreshBoth();
        dialog.RefreshSoundbitesAction = RefreshBoth;

        var gate = Group("Chat soundbites",
            Ui.Check("Allow chat soundbites", sb.Enabled, sb.SetEnabled),
            "Lets chatters trigger short pre-recorded audio clips two ways:\n\n" +
            "  * Inline tag inside a message (single asterisks):\n" +
            "      'wow that game is bad *farts*, this is boring'\n" +
            "    TTS speaks the surrounding text; the soundbite plays exactly where the tag sat.\n\n" +
            "  * Bare ! command:  '!fart'  plays the soundbite, no TTS.\n\n" +
            "Inline tag system:\n" +
            "  *fart*               soundbite\n" +
            "  *pause:N*            N seconds of silence\n" +
            "  *voice:name*         switch voice for the rest of the message\n" +
            "  *slow* / *fast*      speed cursor (70% / 130%)\n" +
            "  *volume:N*           volume cursor\n" +
            "  *pan:left*           stereo placement (also right / center / N)\n" +
            "  *radio* etc.         30 DSP effects; stack with comma: *radio,echo*\n" +
            "  *preset:hype*        expand a configured macro\n" +
            "  *slow,voice:bob*     compound -- ties speed to bob's voice\n" +
            "  */voice* */slow*     revert that cursor to default\n\n" +
            "**bold** and ***triple*** chat emphasis is preserved.\n\n" +
            "On in the starting settings. When off, all *name* tags are stripped from spoken text.");

        var hint = Ui.Hint($"Drop audio files (.wav, .flac, .ogg, .mp3) into:  {sb.SoundbitesDir}");

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
        var entriesGroup = Group("Soundbites", entries);
        var aliasesGroup = Group("Soundbite aliases", aliases);
        Grid.SetRow(gate, 0);
        Grid.SetRow(hint, 1);
        Grid.SetRow(entriesGroup, 2);
        Grid.SetRow(aliasesGroup, 3);
        grid.Children.Add(gate);
        grid.Children.Add(hint);
        grid.Children.Add(entriesGroup);
        grid.Children.Add(aliasesGroup);
        return grid;
    }

    // ---- Soundbite Control -----------------------------------------------

    public static FrameworkElement SoundbiteControl(ChatSettingsDialog dialog)
    {
        var sb = dialog.Services.Soundbites;
        const string tip =
            "Throttle how often a single chatter can fire soundbites.\n\n" +
            "When set, a chatter who triggers ANY soundbite (inline tag or !command) is locked out from " +
            "firing another for this many seconds. Their TTS messages still go through normally during the " +
            "cooldown window -- only the tags are suppressed.\n\n" +
            "Multi-tag messages are checked ONCE -- if the chatter wasn't on cooldown when the message " +
            "arrived, all tags fire and cooldown starts after; if they were, all tags strip silently and " +
            "cooldown is NOT extended.\n\n" +
            "Failed lookups (unknown name, missing file) don't burn the chatter's cooldown. Voice, speed, " +
            "volume, pan and effect changes are free.\n\n" +
            "0 = disabled. Cooldowns are session-only.";
        var cooldown = new IntBox(0, 3600, sb.PerUserCooldown) { ToolTip = tip };
        cooldown.ValueChanged += sb.SetPerUserCooldown;

        var page = new StackPanel();
        page.Children.Add(Group("Per-user cooldown",
            Ui.Row(Ui.Lbl("Per User Cooldown (sec):", tip), cooldown), tip));
        return page;
    }

    // ---- Music -----------------------------------------------------------

    public static FrameworkElement Music(ChatSettingsDialog dialog)
    {
        var music = dialog.Services.Music;
        ListPage page = null!;

        void Refresh() => page.SetItems(music.SortedItems().Select(kv =>
            $"{kv.Key}  ->  {kv.Value}{(File.Exists(Path.Combine(music.MusicDir, kv.Value)) ? "" : "  (missing)")}"));

        NameFileDialog EntryDialog(string title, string name = "", string file = "") => new(
            title, music.ListFiles(),
            $"No audio files in the music folder yet.\n\nDrop .wav / .flac / .ogg / .mp3 files into:\n" +
            $"    {music.MusicDir}\n\nThen re-open this dialog. Each music name maps to exactly one file.",
            "e.g. calm",
            "Name a chatter types to start this music clip. Used as *music:<name>* in chat. " +
            "Case-insensitive. Each name must be unique within the list.",
            $"Audio file inside {music.MusicDir}.",
            name, file, nameProblem: n => TagNames.Problem(n, bare: false));

        void OnAdd()
        {
            var entry = EntryDialog("Add music clip");
            if (Ask(entry, dialog) != true) return;
            var v = entry.Values;
            if (v.Name.Length == 0 || v.FileName.Length == 0) return;
            if (!music.Add(v.Name, v.FileName))
            {
                Warn(dialog, "Duplicate name",
                    $"A music clip named '{v.Name}' already exists. Edit the existing entry instead, or pick a different name.");
                return;
            }
            Refresh();
        }

        void OnEdit()
        {
            int row = page.FirstSelectedRow();
            var items = music.SortedItems();
            if (row < 0 || row >= items.Count) return;
            var entry = EntryDialog("Edit music clip", items[row].Key, items[row].Value);
            if (Ask(entry, dialog) != true) return;
            var v = entry.Values;
            if (v.Name.Length == 0 || v.FileName.Length == 0) return;
            if (!music.Update(items[row].Key, v.Name, v.FileName))
            {
                Warn(dialog, "Name collision",
                    $"A different music clip already uses the name '{v.Name}'. Pick a unique name.");
                return;
            }
            Refresh();
        }

        void OnRemove()
        {
            var items = music.SortedItems();
            foreach (int row in page.SelectedRowsDescending())
            {
                if (row < items.Count) music.Remove(items[row].Key);
            }
            Refresh();
        }

        page = new ListPage(null,
            "Each row reads '<name>  ->  <filename>'. Entries whose file is missing on disk are tagged '(missing)'.",
            Ui.Btn("Add", OnAdd), Ui.Btn("Edit selected", OnEdit), Ui.Btn("Remove selected", OnRemove));
        Refresh();
        dialog.RefreshMusicAction = Refresh;

        int percent = (int)Math.Round(music.Gain * 100, MidpointRounding.ToEven);
        var gainLabel = new TextBlock
        {
            Text = $"{percent}%",
            MinWidth = 44,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var gainSlider = new Slider
        {
            Minimum = 0,
            Maximum = 100,
            Value = percent,
            TickFrequency = 1,
            IsSnapToTickEnabled = true,
            Width = 320,
            VerticalAlignment = VerticalAlignment.Center,
        };
        // Applied live; written to settings once the slider settles (each
        // write is a file save) and when the dialog closes.
        var saveGain = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        bool gainDirty = false;
        void FlushGain()
        {
            saveGain.Stop();
            if (!gainDirty) return;
            gainDirty = false;
            music.SaveGain();
        }
        saveGain.Tick += (_, _) => FlushGain();
        dialog.Closed += (_, _) => FlushGain();
        gainSlider.ValueChanged += (_, e) =>
        {
            music.SetGain(e.NewValue / 100.0, save: false);
            gainDirty = true;
            saveGain.Stop();
            saveGain.Start();
            gainLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{(int)e.NewValue}%");
        };

        var gain = Group("Music gain", Ui.Row(Ui.Lbl("Gain:"), gainSlider, gainLabel),
            "How loud background music plays under foreground TTS / soundbites. Default 30% (~-10 dB) keeps " +
            "voices intelligible. Applies to all music clips uniformly.");
        var hint = Ui.Hint($"Drop audio files (.wav, .flac, .ogg, .mp3) into:  {music.MusicDir}");
        var clips = Group("Music clips", page,
            "Chatters trigger any of these via the *music:<name>* inline tag. The configured clip plays as a " +
            "background bed under their TTS and soundbites until end of message OR */music* OR they switch " +
            "to a different *music:<name>*.\n\nMusic clips are decoded and cached on first use.");

        var dock = new DockPanel();
        DockPanel.SetDock(gain, Dock.Top);
        DockPanel.SetDock(hint, Dock.Top);
        dock.Children.Add(gain);
        dock.Children.Add(hint);
        dock.Children.Add(clips);
        return dock;
    }

    // ---- Inline Presets --------------------------------------------------

    public static FrameworkElement InlinePresets(ChatSettingsDialog dialog)
    {
        var presets = dialog.Services.Presets;
        ListPage page = null!;

        void Refresh() => page.SetItems(presets.SortedItems().Select(kv => $"{kv.Key}  ->  {kv.Value}"));

        void OnAdd()
        {
            var entry = new PresetDialog("Add inline preset");
            if (Ask(entry, dialog) != true) return;
            var (name, body) = entry.Values;
            if (name.Length == 0 || body.Length == 0) return;
            if (!presets.Add(name, body))
            {
                Warn(dialog, "Duplicate name",
                    $"A preset named '{name}' already exists. Edit the existing entry instead, or pick a different name.");
                return;
            }
            Refresh();
        }

        void OnEdit()
        {
            int row = page.FirstSelectedRow();
            var items = presets.SortedItems();
            if (row < 0 || row >= items.Count) return;
            var entry = new PresetDialog("Edit inline preset", items[row].Key, items[row].Value);
            if (Ask(entry, dialog) != true) return;
            var (name, body) = entry.Values;
            if (name.Length == 0 || body.Length == 0) return;
            if (!presets.Rename(items[row].Key, name, body))
            {
                Warn(dialog, "Name collision", $"A different preset already uses the name '{name}'. Pick a unique name.");
                return;
            }
            Refresh();
        }

        void OnRemove()
        {
            var items = presets.SortedItems();
            foreach (int row in page.SelectedRowsDescending())
            {
                if (row < items.Count) presets.Remove(items[row].Key);
            }
            Refresh();
        }

        page = new ListPage(
            "Map *preset:<name>* to a compound-tag body string. Chatters type the short form; it is expanded " +
            "before the message is parsed.",
            "Each row reads '<name>  ->  <body>'. Chatters type *preset:<name>* in chat to expand to *<body>*.\n\n" +
            "Useful patterns:\n  scary    -> voice:demon,cave,slow\n  hype     -> voice:announcer,fast,megaphone\n" +
            "  whispery -> voice:bob,whisper,volume:40\n  rip      -> voice:announcer,megaphone,pause:0.3\n\n" +
            "Nested preset references inside a body are NOT expanded. Unknown preset names pass through as " +
            "literal text so the typo is audible.",
            Ui.Btn("Add", OnAdd), Ui.Btn("Edit selected", OnEdit), Ui.Btn("Remove selected", OnRemove));
        Refresh();
        return page;
    }

    // ---- Extra rows for the Other page -----------------------------------

    /// <summary>Mood inference and the streamer-set limits on inline tags.</summary>
    private static IEnumerable<UIElement> InlineTagRows(ChatSettingsDialog dialog)
    {
        var cf = dialog.Services.ChatFilter;
        var sb = dialog.Services.Soundbites;

        yield return Ui.Check("Infer voice mood from ALL CAPS / ellipsis patterns", cf.InferVoiceMood,
            cf.SetInferVoiceMood,
            "Detect message-level emotional cues and prepend an implicit inline tag pair so the TTS feels " +
            "appropriate.\n\nHeuristics:\n  ALL CAPS message (>= 4 words, >= 80% uppercase)\n" +
            "    -> *megaphone,fast* prefix (shouty)\n  Lots of '...' (>= 2 ellipses)\n" +
            "    -> *whisper,slow* prefix (whispery)\n\nOne-shot per message; the chatter's explicit inline " +
            "tags always override. Needs 'Allow chat soundbites' to be on.");

        UIElement Limit(string label, string tip, int min, int max, int value, Action<int> set)
        {
            var box = new IntBox(min, max, value) { ToolTip = tip };
            box.ValueChanged += set;
            return Ui.Row(Ui.Lbl(label, tip), box);
        }

        yield return Limit("Maximum *pause:N* duration (sec):",
            "Cap on how long one message's *pause:N* directives can hold the speech queue, in total. A chatter " +
            "typing *pause:9999* (or many pauses) gets clamped down to this value. Default 10 seconds.",
            1, 30, sb.PauseMaxSeconds, sb.SetPauseMaxSeconds);
        yield return Limit("Maximum *wait:N* offset (sec):",
            "Cap on the total of the *wait:N* sub-directives inside one mix compound (*A,wait:N,B*, " +
            "*A,wait:N,voice:Y* trailing speech). Default 30 seconds.",
            1, 30, sb.WaitMaxSeconds, sb.SetWaitMaxSeconds);
        yield return Limit("Maximum *volume:N* (%):",
            "Cap on the *volume:N* directive (speech and soundbites). Default 200%; the hard ceiling is 300%. " +
            "Above 100% already-loud sounds can clip.",
            1, 300, sb.VolumeMaxPct, sb.SetVolumeMaxPct);
        yield return Limit("Maximum *mvolume:N* (%):",
            "Cap on the *mvolume:N* directive (music bed only). Default 100% (the music's own configured " +
            "gain); the hard ceiling is 200%.",
            1, 200, sb.MvolumeMaxPct, sb.SetMvolumeMaxPct);
        yield return Limit("Maximum inline tags per message:",
            "Maximum number of inline tag pairs in a single chat message. Past this, excess tags are stripped " +
            "so they don't get spoken. Default 10; the hard ceiling is 20. A compound tag counts as 1.",
            1, 20, sb.MaxTagsPerMessage, sb.SetMaxTagsPerMessage);
    }
}
