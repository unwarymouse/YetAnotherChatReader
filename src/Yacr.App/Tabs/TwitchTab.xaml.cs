using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Yacr.App.Dialogs;
using Yacr.Core.Chat;
using Yacr.Core.Twitch;
using Yacr.Core.Voices;
using Yacr.Core.YouTube;

namespace Yacr.App.Tabs;

public partial class TwitchTab : UserControl
{
    private const int MaxLogLines = 2000;

    private AppServices _services = null!;
    private StatusBarService _status = null!;
    private MainWindow _main = null!;
    private readonly DispatcherTimer _releaseTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _sliderSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private int _logLines;
    private bool _loading = true;

    public TwitchTab()
    {
        InitializeComponent();
        _sliderSaveTimer.Tick += (_, _) => SaveSettings();
    }

    /// <summary>Write the chat sliders now (a drag still waiting on the
    /// save timer included), e.g. before closing or exporting.</summary>
    public void SaveSettings()
    {
        _sliderSaveTimer.Stop();
        if (_services is null || _loading) return;
        _services.Settings.SetInt("chat_speed", ChatSpeed);
        _services.Settings.SetInt("chat_volume", (int)VolumeSlider.Value);
    }

    /// <summary>Chat reader speed, 50-200.</summary>
    public int ChatSpeed => (int)SpeedSlider.Value;

    /// <summary>Chat reader volume as a 0-1 fraction.</summary>
    public float ChatVolume => (float)(VolumeSlider.Value / 100.0);

    public void Initialize(AppServices services, StatusBarService status, MainWindow main,
        bool allowStartupConnect = true)
    {
        _services = services;
        _status = status;
        _main = main;

        _twitch = new Source(ChatConnections.Twitch, "", "", services.Twitch, TwitchRow, TwitchStatusRow,
            ChannelBox, ConnectButton, DisconnectButton, StatusLabel, "Enter a Twitch channel name.",
            text => text.Trim().TrimStart('#').Trim().Length > 0,
            text => "#" + text.Trim().TrimStart('#').Trim().ToLowerInvariant());
        _youTube = new Source(ChatConnections.YouTube, "YouTube ", ChatLog.YouTubeTag, services.YouTube,
            YouTubeRow, YouTubeStatusRow, YouTubeBox, YouTubeConnectButton, YouTubeDisconnectButton, YouTubeStatusLabel,
            "Enter a YouTube channel handle such as @name, or paste a channel or video link.",
            text => YouTubeTarget.Parse(text) != null,
            text => "YouTube " + (YouTubeTarget.Parse(text)?.Label ?? text.Trim()));

        ChannelBox.Text = services.Twitch.SavedChannel;
        YouTubeBox.Text = services.YouTube.SavedChannel;
        EnableTtsCheck.IsChecked = services.Chat.ChatSpeakEnabled;
        AutoReconnectCheck.IsChecked = services.Twitch.AutoReconnect;
        TwitchReadCheck.IsChecked = services.Chat.IsReadAloud("");
        YouTubeReadCheck.IsChecked = services.Chat.IsReadAloud(ChatLog.YouTubeTag);
        SpeedSlider.Value = Math.Clamp(services.Settings.GetInt("chat_speed", 100), 50, 200);
        VolumeSlider.Value = Math.Clamp(services.Settings.GetInt("chat_volume", 100), 1, 200);
        _loading = false;
        ShowConnections(ChatConnections.Load(services.Settings));

        Wire(_twitch, allowStartupConnect);
        Wire(_youTube, allowStartupConnect);
        services.Twitch.EmotesUpdated += r => Dispatcher.BeginInvoke(() => services.Chat.OnEmotesFetched(r));
        services.Chat.LogLine += AppendLog;

        // Messages held by the speech delay are released from here.
        _releaseTimer.Tick += (_, _) => services.Chat.ReleaseDue();
        _releaseTimer.Start();
    }

    /// <summary>Connect one source's events to its row and to the chat
    /// pipeline. Its events arrive on worker threads.</summary>
    private void Wire(Source source, bool allowStartupConnect)
    {
        var controller = source.Controller;
        controller.MessageReceived += m =>
            Dispatcher.BeginInvoke(() => _services.Chat.HandleMessage(m, source.LogTag));
        controller.ModerationReceived += m =>
            Dispatcher.BeginInvoke(() => _services.Chat.HandleModeration(m, source.LogTag));
        controller.StatusChanged += s => Dispatcher.BeginInvoke(() => source.Status.Text = s);
        controller.ConnectionClosed += () => Dispatcher.BeginInvoke(() => OnClosed(source));
        controller.ConnectionEnded += () => Dispatcher.BeginInvoke(() => _services.Chat.ResetStickySpeaker(source.LogTag));
        controller.Reconnecting += (attempt, _) => Dispatcher.BeginInvoke(() =>
        {
            if (attempt == 1) AppendLog($"--- {source.LogPrefix}connection lost; reconnecting ---");
        });
        controller.Reconnected += () => Dispatcher.BeginInvoke(() => AppendLog($"--- {source.LogPrefix}reconnected ---"));

        // Auto reconnect also covers a restart: pick up where the app left off.
        if (allowStartupConnect && _shown.Contains(source.Id) && controller.ShouldConnectOnStartup)
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => Connect(source));
    }

    /// <summary>Re-read the channel, the chat TTS switch and the sliders
    /// after a settings import.</summary>
    public void ReloadFromSettings()
    {
        _loading = true;
        _sliderSaveTimer.Stop();
        ChannelBox.Text = _services.Twitch.SavedChannel;
        YouTubeBox.Text = _services.YouTube.SavedChannel;
        EnableTtsCheck.IsChecked = _services.Chat.ChatSpeakEnabled;
        AutoReconnectCheck.IsChecked = _services.Twitch.AutoReconnect;
        TwitchReadCheck.IsChecked = _services.Chat.IsReadAloud("");
        YouTubeReadCheck.IsChecked = _services.Chat.IsReadAloud(ChatLog.YouTubeTag);
        SpeedSlider.Value = Math.Clamp(_services.Settings.GetInt("chat_speed", 100), 50, 200);
        VolumeSlider.Value = Math.Clamp(_services.Settings.GetInt("chat_volume", 100), 1, 200);
        _loading = false;
        ShowConnections(ChatConnections.Load(_services.Settings));
    }

    // ---- Connection ------------------------------------------------------

    /// <summary>One row of the Connection group: a chat source and its controls.</summary>
    /// <param name="LogPrefix">Starts this source's system lines in the chat log ("" for Twitch).</param>
    /// <param name="LogTag">Marks this source's chat lines in the log ("" for Twitch).</param>
    /// <param name="Id">A <see cref="ChatConnections"/> id.</param>
    private sealed record Source(string Id, string LogPrefix, string LogTag, ChatSourceController Controller,
        FrameworkElement Row, FrameworkElement StatusRow, TextBox Box, Button ConnectButton, Button DisconnectButton, TextBlock Status, string EmptyMessage,
        Func<string, bool> IsValid, Func<string, string> Describe);

    private Source _twitch = null!;
    private Source _youTube = null!;
    private List<string> _shown = new();

    private Source SourceFor(string id) => id == ChatConnections.YouTube ? _youTube : _twitch;

    /// <summary>Connecting, connected or reconnecting: Disconnect is live
    /// from Connect until the connection has closed.</summary>
    private static bool IsActive(Source source) => source.DisconnectButton.IsEnabled;

    private void OnConnections(object sender, RoutedEventArgs e)
    {
        var dialog = new ConnectionsDialog(_shown, id => IsActive(SourceFor(id))) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true) return;
        ChatConnections.Save(_services.Settings, dialog.Added);
        ShowConnections(dialog.Added);
    }

    /// <summary>Show the rows for <paramref name="ids"/> only; a source
    /// that is hidden while connected is disconnected.</summary>
    private void ShowConnections(IEnumerable<string> ids)
    {
        _shown = ids.ToList();
        bool firstRow = true;
        foreach (var source in new[] { _twitch, _youTube })
        {
            bool shown = _shown.Contains(source.Id);
            var visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            source.Row.Visibility = visibility;
            source.StatusRow.Visibility = visibility;
            source.Row.Margin = new Thickness(0, shown && !firstRow ? 6 : 0, 0, 0);
            source.StatusRow.Margin = new Thickness(0, shown && !firstRow ? 2 : 0, 0, 0);
            if (shown) firstRow = false;
            else if (IsActive(source)) Disconnect(source);
        }
        NoConnectionsHint.Visibility = _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnChannelKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Connect(_twitch);
    }

    private void OnYouTubeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Connect(_youTube);
    }

    private void OnConnect(object sender, RoutedEventArgs e) => Connect(_twitch);

    private void OnDisconnect(object sender, RoutedEventArgs e) => Disconnect(_twitch);

    private void OnYouTubeConnect(object sender, RoutedEventArgs e) => Connect(_youTube);

    private void OnYouTubeDisconnect(object sender, RoutedEventArgs e) => Disconnect(_youTube);

    private void Connect(Source source)
    {
        if (source.Controller.IsConnected) return;
        string text = source.Box.Text.Trim();
        if (!source.IsValid(text))
        {
            MessageBox.Show(Window.GetWindow(this), source.EmptyMessage, "No channel",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        source.ConnectButton.IsEnabled = false;
        source.Box.IsEnabled = false;
        source.DisconnectButton.IsEnabled = true;
        string target = source.Describe(text);
        source.Status.Text = $"Connecting to {target}...";
        AppendLog($"--- joining {target} ---");
        source.Controller.Connect(text);
    }

    private static void Disconnect(Source source)
    {
        // Waiting for the connection to close can take a moment; keep the UI live.
        source.DisconnectButton.IsEnabled = false;
        Task.Run(source.Controller.Disconnect);
    }

    private void OnClosed(Source source)
    {
        source.ConnectButton.IsEnabled = true;
        source.Box.IsEnabled = true;
        source.DisconnectButton.IsEnabled = false;
        // When the connection ended by itself, keep the reason on screen.
        string status = source.Status.Text;
        if (!status.StartsWith("Error", StringComparison.Ordinal)
            && !status.StartsWith("The live stream has ended", StringComparison.Ordinal))
            source.Status.Text = "Disconnected.";
        AppendLog($"--- {source.LogPrefix}disconnected ---");
    }

    private void OnAutoReconnectChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool on = AutoReconnectCheck.IsChecked == true;
        _services.Twitch.SetAutoReconnect(on);
        _services.YouTube.SetAutoReconnect(on);
    }

    // ---- Toggles, sliders, buttons ---------------------------------------

    private void OnReadAloudChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var check = (CheckBox)sender;
        _services.Chat.SetReadAloud(check == YouTubeReadCheck ? ChatLog.YouTubeTag : "", check.IsChecked == true);
    }

    private void OnEnableTtsChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _services.Chat.SetChatSpeakEnabled(EnableTtsCheck.IsChecked == true);
    }

    private void OnChatSettings(object sender, RoutedEventArgs e) => _main.OpenChatSettings();

    private void OnSpeedChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SpeedLabel != null)
            SpeedLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{e.NewValue / 100:0.00}x");
        QueueSliderSave();
    }

    private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VolumeLabel != null)
            VolumeLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{(int)e.NewValue}%");
        QueueSliderSave();
    }

    /// <summary>Persist the sliders shortly after the user stops dragging.</summary>
    private void QueueSliderSave()
    {
        if (_loading) return;
        _sliderSaveTimer.Stop();
        _sliderSaveTimer.Start();
    }

    private void OnSkip(object sender, RoutedEventArgs e) => _services.ChatSpeaker.SkipCurrent();

    private void OnClearLog(object sender, RoutedEventArgs e)
    {
        LogBox.Clear();
        _logLines = 0;
    }

    // ---- Chat log --------------------------------------------------------

    /// <summary>Dev helper for screenshots: show sample channels and chat
    /// lines without connecting or speaking.</summary>
    public void ShowDemo(string channel, string youTubeHandle, IEnumerable<string> lines)
    {
        ShowConnections(ChatConnections.All);
        ChannelBox.Text = channel;
        YouTubeBox.Text = youTubeHandle;
        StatusLabel.Text = $"Connected to #{channel}";
        YouTubeStatusLabel.Text = $"Connected to {youTubeHandle}";
        ConnectButton.IsEnabled = YouTubeConnectButton.IsEnabled = false;
        DisconnectButton.IsEnabled = YouTubeDisconnectButton.IsEnabled = true;
        foreach (var line in lines) AppendLog(line);
    }

    private void AppendLog(string line)
    {
        bool atEnd = LogBox.VerticalOffset + LogBox.ViewportHeight >= LogBox.ExtentHeight - 4;
        LogBox.AppendText(_logLines == 0 ? line : Environment.NewLine + line);
        _logLines++;
        if (_logLines > MaxLogLines)
        {
            // Drop the oldest lines so the log cannot grow without bound.
            string text = LogBox.Text;
            int cut = 0;
            for (int drop = _logLines - MaxLogLines; drop > 0; drop--)
            {
                int newline = text.IndexOf('\n', cut);
                if (newline < 0) break;
                cut = newline + 1;
            }
            if (cut > 0)
            {
                LogBox.Text = text[cut..];
                _logLines = MaxLogLines;
                atEnd = true;
            }
        }
        if (atEnd) LogBox.ScrollToEnd();
    }

    private void OnLogRightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (LogBox.SelectionLength > 0)
        {
            string selected = LogBox.SelectedText.Trim();
            bool multiWord = selected.Any(c => c is ' ' or '\t' or '\r' or '\n');
            if (selected.Length > 0 && !multiWord)
            {
                ShowWordMenu(selected);
                return;
            }
            if (ChatLog.ParseNickFromLine(selected) is { } selectedNick) ShowNickMenu(selectedNick);
            return;
        }

        // No selection: act on the whole line under the pointer and
        // highlight it so the target is visible.
        int index = LogBox.GetCharacterIndexFromPoint(e.GetPosition(LogBox), snapToText: true);
        if (index < 0) return;
        string all = LogBox.Text;
        if (all.Length == 0) return;
        index = Math.Min(index, all.Length - 1);
        // The logical line (the box wraps long lines visually).
        int start = index > 0 ? all.LastIndexOf('\n', index - 1) + 1 : 0;
        int end = all.IndexOf('\n', start);
        if (end < 0) end = all.Length;
        string line = all[start..end].TrimEnd('\r');
        if (ChatLog.ParseNickFromLine(line) is not { } nick) return;   // system line
        LogBox.Focus();
        LogBox.Select(start, line.Length);
        ShowNickMenu(nick);
    }

    private void ShowMenu(ContextMenu menu)
    {
        menu.PlacementTarget = LogBox;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    private static MenuItem Item(string header, Action onClick)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => onClick();
        return item;
    }

    private void ShowNickMenu(string nick)
    {
        var mute = new MenuItem { Header = $"Mute {nick}" };
        foreach (var (label, seconds) in ChatLog.MuteDurations)
            mute.Items.Add(Item(label, () => QuickMute(nick, seconds, label)));

        var name = new MenuItem { Header = $"Name options for {nick}" };
        name.Items.Add(Item("Custom Voice...", () => CustomVoiceForNick(nick)));
        name.Items.Add(Item("Replace Name...", () => ReplaceNameForNick(nick)));

        var menu = new ContextMenu();
        menu.Items.Add(mute);
        menu.Items.Add(name);
        ShowMenu(menu);
    }

    private void ShowWordMenu(string word)
    {
        // Strip edge punctuation so right-clicking "hi!" acts on "hi".
        string cleaned = word.Trim().Trim(Filters.EmotePunctChars);
        if (cleaned.Length == 0) return;
        var menu = new ContextMenu();
        menu.Items.Add(Item($"Block word: '{cleaned}'", () => BlockWord(cleaned)));
        menu.Items.Add(Item($"Replace word: '{cleaned}'", () => ReplaceWord(cleaned)));
        ShowMenu(menu);
    }

    // ---- Quick actions ---------------------------------------------------

    private bool? Ask(Window dialog)
    {
        dialog.Owner = Window.GetWindow(this);
        return dialog.ShowDialog();
    }

    private void QuickMute(string nick, int? seconds, string label)
    {
        _services.ChatFilter.Mute(nick, seconds);
        _services.Chat.StopChatter(nick);
        _status.Show($"Muted {nick} ({label.ToLowerInvariant()}).", 4000);
    }

    private void CustomVoiceForNick(string nick)
    {
        string key = nick.Trim().ToLowerInvariant();
        var cf = _services.ChatFilter;
        var (speed, volume) = _main.TtsDefaults();
        var dialog = cf.CustomVoices.TryGetValue(key, out var existing)
            ? new AddCustomVoiceDialog(_services, speed, volume, key, existing.VoiceName,
                existing.Speed, existing.Volume, lockNick: true)
            : new AddCustomVoiceDialog(_services, speed, volume, key);
        if (Ask(dialog) != true) return;
        var v = dialog.Values;
        // A new entry's name box is editable: save under the name the user
        // left there (as Chat Settings > Add does), not the clicked nick.
        if (v.Nick.Length == 0 || v.VoiceName.Length == 0) return;
        if (v.Nick != key && cf.CustomVoices.ContainsKey(v.Nick) && MessageBox.Show(Window.GetWindow(this),
                $"{v.Nick} already has a custom voice. Replace it?", "Replace custom voice",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        cf.CustomVoices[v.Nick] = new CustomVoice(v.VoiceName, v.Speed, v.Volume);
        cf.SaveCustomVoices();
        _main.OpenChatSettingsDialog?.RefreshCustomVoices();
    }

    private void ReplaceNameForNick(string nick)
    {
        string key = nick.Trim().ToLowerInvariant();
        var cf = _services.ChatFilter;
        int existing = cf.NameReplacements.FindIndex(p => p.Find.ToLowerInvariant() == key);
        var dialog = new PairDialog("Change Name", key, existing >= 0 ? cf.NameReplacements[existing].Replace : "",
            "Name:", "e.g. unwarymouse", "Replacement", "e.g. Claude");
        if (Ask(dialog) != true) return;
        var (find, replace) = dialog.Values;
        if (find.Length == 0) return;
        // The Find text may have been edited to a name with its own entry.
        int target = cf.NameReplacements.FindIndex(p => p.Find.ToLowerInvariant() == find.ToLowerInvariant());
        if (target < 0) target = existing;
        if (target >= 0) cf.NameReplacements[target] = (find, replace);
        else cf.NameReplacements.Add((find, replace));
        cf.SaveNameReplacements();
    }

    private void BlockWord(string word)
    {
        var cf = _services.ChatFilter;
        bool Blocked(string w) => cf.BlockedWords.Any(b => b.ToLowerInvariant() == w.ToLowerInvariant());
        if (Blocked(word))
        {
            _status.Show($"'{word}' is already on the blocked list.", 4000);
            return;
        }
        var dialog = new InputDialog("Add blocked word", "Word or phrase:", word);
        if (Ask(dialog) != true) return;
        string text = dialog.Value.Trim();
        if (text.Length == 0 || Blocked(text)) return;
        cf.BlockedWords.Add(text);
        cf.SaveBlockedWords();
        _main.OpenChatSettingsDialog?.AddBlockedWord(text);
    }

    private void ReplaceWord(string word)
    {
        var cf = _services.ChatFilter;
        int existing = cf.Replacements.FindIndex(p => p.Find.ToLowerInvariant() == word.ToLowerInvariant());
        var dialog = new PairDialog(existing >= 0 ? "Edit replacer" : "Add replacer", word,
            existing >= 0 ? cf.Replacements[existing].Replace : "");
        if (Ask(dialog) != true) return;
        var (find, replace) = dialog.Values;
        if (find.Length == 0) return;
        int target = cf.Replacements.FindIndex(p => p.Find.ToLowerInvariant() == find.ToLowerInvariant());
        if (target < 0) target = existing;
        if (target >= 0) cf.Replacements[target] = (find, replace);
        else cf.Replacements.Add((find, replace));
        cf.SaveReplacements();
    }

    // ---- Dev helper ------------------------------------------------------

    /// <summary>Feed simulated chat through the real pipeline, then make
    /// one real anonymous connection. Used by <c>--selftest</c>; restores
    /// the settings it touches.</summary>
    public async Task<string> RunSelfTestAsync()
    {
        var report = new System.Text.StringBuilder();
        var chat = _services.Chat;
        bool wasEnabled = chat.ChatSpeakEnabled;
        double savedVolume = VolumeSlider.Value;
        string savedChannel = _services.Settings.GetStr("twitch_channel", "");
        int linesBefore = _logLines;

        _loading = true;                       // do not persist the test volume
        VolumeSlider.Value = 15;
        chat.SetChatSpeakEnabled(true);
        // A speech delay or a first-time-chatter count would hold or skip
        // the test lines (and read the held ones out later, mid-way through
        // the connection checks): nothing below would be tested.
        int savedDelay = chat.SpeechDelaySeconds;
        int savedMinCount = _services.ChatFilter.MinMessageCount;
        chat.SetSpeechDelaySeconds(0);
        _services.ChatFilter.SetMinMessageCount(0);
        chat.HandleMessage(new IrcChatMessage("selftest_alice", "hello from the self test", false, ""));
        chat.HandleMessage(new IrcChatMessage("selftest_alice", "second line", false, ""));
        chat.HandleMessage(new IrcChatMessage("selftest_bob", "spam http://example.invalid/x", false, ""));
        chat.HandleMessage(new IrcChatMessage("selftest_bob", "waves", true, ""));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await Task.Delay(300);
        while (!_services.Speaker.IsIdle && clock.Elapsed < TimeSpan.FromSeconds(40)) await Task.Delay(50);
        report.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"chat: logged={_logLines - linesBefore} idle={_services.Speaker.IsIdle} " +
            $"lastSpoken={_services.Twitch.LastSpokenNick} seconds={clock.Elapsed.TotalSeconds:F1}"));
        report.AppendLine("chat log tail: " + string.Join(" | ",
            LogBox.Text.Split('\n').TakeLast(4).Select(l => l.Trim())));

        // Chat commands and an intro stinger, through the same entry point as real chat.
        var cf = _services.ChatFilter;
        var stingers = _services.IntroStingers;
        bool savedVoiceCommand = cf.VoiceCommandEnabled;
        bool savedStingers = stingers.Enabled;
        cf.SetVoiceCommandEnabled(true);
        string voiceName = _services.Voices.Voices.Count > 0
            ? VoiceController.StripLabelDecorations(_services.Voices.Voices[0].Label)
            : "none";
        chat.HandleMessage(new IrcChatMessage("selftest_cmd", $"!setvoice {voiceName} 1.2", false, ""));
        bool voiceSet = cf.CustomVoices.TryGetValue("selftest_cmd", out var assigned);
        chat.HandleMessage(new IrcChatMessage("selftest_cmd", "!resetvoice", false, ""));
        report.AppendLine($"commands: setvoice={voiceSet} speed={assigned?.Speed} " +
                          $"reset={!cf.CustomVoices.ContainsKey("selftest_cmd")}");
        cf.SetVoiceCommandEnabled(savedVoiceCommand);

        stingers.SetEnabled(true);
        stingers.Entries.Add(new IntroStinger("selftest_carol", IntroStingersController.KindTts,
            "{Nick} has entered the chat"));
        chat.HandleMessage(new IrcChatMessage("selftest_carol", "hello", false, ""));
        chat.HandleMessage(new IrcChatMessage("selftest_carol", "again", false, ""));
        clock.Restart();
        await Task.Delay(300);
        while (!_services.Speaker.IsIdle && clock.Elapsed < TimeSpan.FromSeconds(40)) await Task.Delay(50);
        report.AppendLine($"stinger: seen={stingers.IsSeen("selftest_carol")} idle={_services.Speaker.IsIdle}");
        stingers.Entries.RemoveAll(e => e.Nick == "selftest_carol");
        stingers.SetEnabled(savedStingers);
        chat.SetSpeechDelaySeconds(savedDelay);
        _services.ChatFilter.SetMinMessageCount(savedMinCount);

        bool savedAuto = _services.Twitch.AutoReconnect;
        bool savedWasConnected = _services.Settings.GetBool("twitch_was_connected", false);

        // Live check: an anonymous read-only join.
        ChannelBox.Text = "twitch";
        OnConnect(this, new RoutedEventArgs());
        clock.Restart();
        while (!StatusLabel.Text.StartsWith("Connected", StringComparison.Ordinal)
               && !StatusLabel.Text.StartsWith("Error", StringComparison.Ordinal)
               && clock.Elapsed < TimeSpan.FromSeconds(15))
            await Task.Delay(100);
        report.AppendLine($"connect: status=\"{StatusLabel.Text}\"");
        await Task.Delay(1500);                // let the emote fetch land
        report.AppendLine($"emotes: {chat.EmoteStatus}");

        // Auto reconnect: cut the live connection and watch it come back.
        _services.Twitch.SetAutoReconnect(true);
        _services.Twitch.DropConnection();
        clock.Restart();
        while (!StatusLabel.Text.StartsWith("Connection lost", StringComparison.Ordinal)
               && clock.Elapsed < TimeSpan.FromSeconds(5))
            await Task.Delay(50);
        string lost = StatusLabel.Text;
        while (!StatusLabel.Text.StartsWith("Connected", StringComparison.Ordinal)
               && clock.Elapsed < TimeSpan.FromSeconds(20))
            await Task.Delay(100);
        await Task.Delay(200);
        report.AppendLine($"auto reconnect: lost=\"{lost}\" then=\"{StatusLabel.Text}\" " +
                          $"logged={LogBox.Text.Contains("--- reconnected ---", StringComparison.Ordinal)}");
        await Task.Run(_services.Twitch.Disconnect);
        await Task.Delay(300);
        report.AppendLine($"disconnect: status=\"{StatusLabel.Text}\" connectEnabled={ConnectButton.IsEnabled}");

        // YouTube: join a stream that is always live, with no login, and
        // wait for one new message. Nothing from it is spoken.
        string savedYouTube = _services.YouTube.SavedChannel;
        bool savedYouTubeWasConnected = _services.Settings.GetBool("youtube_was_connected", false);
        chat.SetChatSpeakEnabled(false);
        int[] youTubeMessages = { 0 };
        void CountYouTube(IrcChatMessage _) => Interlocked.Increment(ref youTubeMessages[0]);
        _services.YouTube.MessageReceived += CountYouTube;
        YouTubeBox.Text = "@LofiGirl";
        Connect(_youTube);
        clock.Restart();
        while (!YouTubeStatusLabel.Text.StartsWith("Connected", StringComparison.Ordinal)
               && !YouTubeStatusLabel.Text.StartsWith("Error", StringComparison.Ordinal)
               && clock.Elapsed < TimeSpan.FromSeconds(25))
            await Task.Delay(100);
        string youTubeStatus = YouTubeStatusLabel.Text;
        clock.Restart();
        while (Volatile.Read(ref youTubeMessages[0]) == 0 && clock.Elapsed < TimeSpan.FromSeconds(20))
            await Task.Delay(200);
        await Task.Delay(300);                 // let the message reach the log
        bool youTubeLogged = LogBox.Text.Contains("] [YT] ", StringComparison.Ordinal);
        await Task.Run(_services.YouTube.Disconnect);
        await Task.Delay(300);
        _services.YouTube.MessageReceived -= CountYouTube;
        report.AppendLine($"youtube: status=\"{youTubeStatus}\" messages={youTubeMessages[0]} logged={youTubeLogged} " +
                          $"after=\"{YouTubeStatusLabel.Text}\" connectEnabled={YouTubeConnectButton.IsEnabled}");
        YouTubeBox.Text = savedYouTube;
        _services.Settings.SetStr("youtube_channel", savedYouTube);
        _services.Settings.SetBool("youtube_was_connected", savedYouTubeWasConnected);

        chat.SetChatSpeakEnabled(wasEnabled);
        VolumeSlider.Value = savedVolume;
        _loading = false;
        ChannelBox.Text = savedChannel;
        _services.Settings.SetStr("twitch_channel", savedChannel);
        _services.Twitch.SetAutoReconnect(savedAuto);
        _services.Settings.SetBool("twitch_was_connected", savedWasConnected);
        _services.Twitch.LastSpokenNick = null;
        return report.ToString();
    }
}
