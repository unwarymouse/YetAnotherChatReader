using System.IO;
using System.Text;
using System.Windows;
using Microsoft.Win32;
using Yacr.Core.Chat;
using Yacr.Core.Text;

namespace Yacr.App.Dialogs;

internal static partial class ChatSettingsPages
{
    // ---- setVoice Pool ---------------------------------------------------

    public static FrameworkElement VoicePool(ChatSettingsDialog dialog)
    {
        var services = dialog.Services;
        var cf = services.ChatFilter;
        ListPage page = null!;

        string LabelFor(string voiceId, string missingSeparator) =>
            services.Voices.FindById(voiceId)?.Label ?? $"{voiceId}{missingSeparator}(missing)";

        void Populate() =>
            page.SetItems(cf.VoicePool.Select(e => $"{LabelFor(e.VoiceId, "  ")}  ->  {e.Shorthand}"));

        bool ShorthandTaken(string shorthand, int exceptRow = -1)
        {
            string needle = shorthand.ToLowerInvariant();
            for (int i = 0; i < cf.VoicePool.Count; i++)
            {
                if (i != exceptRow && cf.VoicePool[i].Shorthand.ToLowerInvariant() == needle) return true;
            }
            return false;
        }

        // !setvoice reads trailing numbers as speed/volume: "Agent 47" would
        // arrive as "Agent" at speed 47 and never match.
        bool ShorthandUsable(string shorthand)
        {
            var (name, _, _) = Yacr.Core.Chat.ChatCommandHandler.ParseSetVoiceArgs(shorthand);
            if (string.Equals(name.Trim(), shorthand.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
            Warn(dialog, "Shorthand can't be typed",
                $"!setvoice {shorthand} would be read as name {PyText.Repr(name)} plus speed/volume numbers, " +
                "so chatters could never pick this entry. Use a shorthand that doesn't end in a number.");
            return false;
        }

        void OnAdd()
        {
            var entry = new VoicePoolEntryDialog(services.Voices.Voices);
            if (Ask(entry, dialog) != true) return;
            var (voiceId, shorthand) = entry.Values;
            if (voiceId.Length == 0 || shorthand.Length == 0 || !ShorthandUsable(shorthand)) return;
            if (ShorthandTaken(shorthand))
            {
                Warn(dialog, "Duplicate shorthand",
                    $"A pool entry with shorthand {PyText.Repr(shorthand)} already exists. Pick a different " +
                    "shorthand or edit the existing entry.");
                return;
            }
            cf.VoicePool.Add((voiceId, shorthand));
            cf.SaveVoicePool();
            Populate();
        }

        void OnEdit()
        {
            int row = page.FirstSelectedRow();
            if (row < 0 || row >= cf.VoicePool.Count) return;
            var (oldVoiceId, oldShorthand) = cf.VoicePool[row];
            var entry = new VoicePoolEntryDialog(services.Voices.Voices, editing: true, oldVoiceId, oldShorthand);
            if (Ask(entry, dialog) != true) return;
            var (voiceId, shorthand) = entry.Values;
            if (voiceId.Length == 0 || shorthand.Length == 0 || !ShorthandUsable(shorthand)) return;
            if (ShorthandTaken(shorthand, row))
            {
                Warn(dialog, "Duplicate shorthand",
                    $"A different pool entry already uses the shorthand {PyText.Repr(shorthand)}. Pick a unique one.");
                return;
            }
            cf.VoicePool[row] = (voiceId, shorthand);
            cf.SaveVoicePool();
            Populate();
        }

        void OnRemove()
        {
            foreach (int row in page.SelectedRowsDescending())
            {
                if (row < cf.VoicePool.Count) cf.VoicePool.RemoveAt(row);
            }
            cf.SaveVoicePool();
            Populate();
        }

        void OnExportCsv()
        {
            if (cf.VoicePool.Count == 0)
            {
                MessageBox.Show(dialog, "The setVoice pool is empty. Add some entries first, then export.",
                    "Nothing to export", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var save = new SaveFileDialog
            {
                Title = "Export setVoice pool to CSV",
                FileName = "voice_pool.csv",
                InitialDirectory = services.Paths.Root,
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
            };
            if (save.ShowDialog(dialog) != true) return;

            var rows = cf.VoicePool.Select(e => (e.Shorthand, LabelFor(e.VoiceId, " "))).ToList();
            try
            {
                File.WriteAllText(save.FileName, VoicePoolCsv.Build(rows), new UTF8Encoding(false));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(dialog, $"Couldn't write {save.FileName}:\n\n{ex.Message}", "Export failed",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            MessageBox.Show(dialog,
                $"Wrote {rows.Count} pool entr{(rows.Count == 1 ? "y" : "ies")} to:\n\n{save.FileName}",
                "Export complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        page = new ListPage(
            "Approved voices for the !setvoice chat command. Each entry maps a chatter-typed shorthand " +
            "(e.g. 'Dagoth Ur') to one of the voices currently in the Main Voice list.\n\n" +
            "Pool empty: chatters can pick any discovered voice by its real name (legacy behavior).\n" +
            "Pool non-empty: chatters can ONLY pick voices listed here, by their shorthand.",
            "Each row reads '<voice label>  ->  <shorthand>'. The shorthand is what a chatter types after " +
            "!setvoice; the label is the voice actually used.",
            Ui.Btn("Add", OnAdd), Ui.Btn("Edit selected", OnEdit), Ui.Btn("Remove selected", OnRemove),
            Ui.Btn("Export CSV", OnExportCsv,
                "Save the current pool to a CSV file (shorthand, voice label). Handy for building a Nightbot " +
                "!availableVoices command -- open the CSV in a spreadsheet, copy the shorthand column, paste."));
        Populate();
        // Voices may have been added or removed since the page was built.
        page.IsVisibleChanged += (_, _) => { if (page.IsVisible) Populate(); };
        return page;
    }

    // ---- Intro Stingers --------------------------------------------------

    public static FrameworkElement IntroStingers(ChatSettingsDialog dialog)
    {
        var services = dialog.Services;
        var stingers = services.IntroStingers;
        ListPage page = null!;

        void Populate()
        {
            var valid = services.Soundbites.UniqueNames().Select(n => n.ToLowerInvariant()).ToHashSet();
            page.SetItems(stingers.Entries.Select(e => e.Kind == IntroStingersController.KindSoundbite
                ? $"{e.Nick}:  Soundbite  ->  {e.Content}{(valid.Contains(e.Content.ToLowerInvariant()) ? "" : "  (missing)")}"
                : $"{e.Nick}:  TTS  ->  {PyText.Repr(e.Content)}"));
        }

        bool NickTaken(string nick, int exceptRow = -1)
        {
            string needle = nick.ToLowerInvariant();
            for (int i = 0; i < stingers.Entries.Count; i++)
            {
                if (i != exceptRow && stingers.Entries[i].Nick.ToLowerInvariant() == needle) return true;
            }
            return false;
        }

        void OnAdd()
        {
            var entry = new IntroStingerEntryDialog(services.Soundbites.UniqueNames());
            if (Ask(entry, dialog) != true) return;
            var (nick, kind, content) = entry.Values;
            if (nick.Length == 0 || content.Length == 0) return;
            if (NickTaken(nick))
            {
                Warn(dialog, "Duplicate nick",
                    $"An intro stinger for {PyText.Repr(nick)} already exists. Edit the existing entry instead.");
                return;
            }
            stingers.Entries.Add(new IntroStinger(nick, kind, content));
            stingers.Save();
            Populate();
        }

        void OnEdit()
        {
            int row = page.FirstSelectedRow();
            if (row < 0 || row >= stingers.Entries.Count) return;
            var old = stingers.Entries[row];
            var entry = new IntroStingerEntryDialog(services.Soundbites.UniqueNames(), editing: true,
                old.Nick, old.Kind, old.Content);
            if (Ask(entry, dialog) != true) return;
            var (nick, kind, content) = entry.Values;
            if (nick.Length == 0 || content.Length == 0) return;
            if (NickTaken(nick, row))
            {
                Warn(dialog, "Duplicate nick",
                    $"A different intro stinger already covers {PyText.Repr(nick)}. Pick a different nick.");
                return;
            }
            stingers.Entries[row] = new IntroStinger(nick, kind, content);
            stingers.Save();
            Populate();
        }

        void OnRemove()
        {
            foreach (int row in page.SelectedRowsDescending())
            {
                if (row < stingers.Entries.Count) stingers.Entries.RemoveAt(row);
            }
            stingers.Save();
            Populate();
        }

        void OnPreview()
        {
            int row = page.FirstSelectedRow();
            if (row < 0)
            {
                dialog.Status.Show("Preview: pick an intro stinger from the list first.", 3000);
                return;
            }
            if (row >= stingers.Entries.Count) return;
            var e = stingers.Entries[row];
            services.ChatSpeaker.FireIntroStinger(e.Nick, e.Kind, e.Content, "Preview intro");
        }

        page = new ListPage(null,
            "Each row reads '<nick>:  <kind>  ->  <content>'. Soundbite rows whose target soundbite no " +
            "longer exists are tagged '(missing)'.",
            Ui.Btn("Add", OnAdd), Ui.Btn("Edit selected", OnEdit), Ui.Btn("Remove selected", OnRemove),
            Ui.Btn("Preview selected", OnPreview,
                "Hear the selected stinger without waiting for the chatter to first-speak. Routes through " +
                "the chat-speak worker so it sounds exactly like what the chatter will trigger."));
        page.AddTop(Group("Intro stingers",
            Ui.Check("Allow intro stingers", stingers.Enabled, stingers.SetEnabled),
            "Plays a per-chatter announcement the FIRST time a configured\n" +
            "chatter speaks each session. Two kinds:\n\n" +
            "  Soundbite -- play an existing soundbite. Same lookup as\n" +
            "               '!name' or '*name*' chat triggers.\n" +
            "  TTS       -- synthesize a templated announcement.\n" +
            "               Templates support {nick} substitution.\n" +
            "               e.g. '{nick} has entered the chat and says hello'\n\n" +
            "Stinger fires before the chatter's actual message TTS, so\n" +
            "they get the announcement followed by their words. The seen\n" +
            "set is session-only -- restarting the app gives everyone a\n" +
            "clean slate.\n\n" +
            "OFF by default; toggling off also clears the session 'seen'\n" +
            "tracker so re-enabling starts everyone fresh."));
        Populate();
        // Soundbites may have been added or removed on their own page.
        page.IsVisibleChanged += (_, _) => { if (page.IsVisible) Populate(); };
        return page;
    }
}
