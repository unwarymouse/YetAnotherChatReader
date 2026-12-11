using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Yacr.App.Dialogs;
using Yacr.App.Help;
using Microsoft.Win32;
using Yacr.Core;

namespace Yacr.App;

public partial class MainWindow : Window
{
    public const string AppName = "Yet Another Chat Reader";

    private readonly AppServices _services;
    private StatusLogDialog? _statusLog;
    private readonly HotkeyService _hotkey = new();

    /// <param name="automation">True for the dev launch switches, which
    /// must not join a channel on their own.</param>
    public MainWindow(AppServices services, bool automation = false)
    {
        _services = services;
        InitializeComponent();

        Status = new StatusBarService(services.StatusHistory, Dispatcher);
        Status.TextChanged += text => StatusText.Text = text;
        // Mirror every status message into the Log tab so nothing is lost
        // when it scrolls off the bar.
        services.StatusHistory.NewMessage += (ts, msg) =>
            AppLog.Write($"[{ts}] [STATUS] {msg}{Environment.NewLine}");

        RestoreGeometry();
        Status.Show($"Voices folder: {services.Paths.VoicesDir}");
        TtsTabView.Initialize(services, Status, OpenStatusLog, OpenTtsSettings);
        TwitchTabView.Initialize(services, Status, this, allowStartupConnect: !automation);

        // The chat speaker reads the main voice and chat sliders from the UI.
        services.ChatSpeaker.CurrentMainVoice = () => TtsTabView.CurrentVoice;
        services.ChatSpeaker.DefaultSpeed = () => TwitchTabView.ChatSpeed;
        services.ChatSpeaker.DefaultVolume = () => TwitchTabView.ChatVolume;
        services.ChatSpeaker.ShowStatus = Status.Show;
        services.Commands.OnStatus = Status.Show;
        // A !setvoice / !resetvoice changes the list the Custom voices page shows.
        services.Commands.OnDialogRefresh = () => OpenChatSettingsDialog?.RefreshCustomVoices();

        _hotkey.Pressed += services.ChatSpeaker.SkipCurrent;
        SourceInitialized += (_, _) =>
        {
            _hotkey.Attach(this);
            ApplySkipHotkey(services.Settings.GetStr("skip_hotkey", ""));
        };
        Closing += (_, _) => OnWindowClosing();
    }

    public StatusBarService Status { get; }

    // ---- Menu handlers ---------------------------------------------------

    private void OnSave(object sender, RoutedEventArgs e) => SaveAll(announce: true);

    private void OnQuit(object sender, RoutedEventArgs e) => Close();

    private void OnTtsSettings(object sender, RoutedEventArgs e) => OpenTtsSettings();

    private void OnAbout(object sender, RoutedEventArgs e) =>
        MessageBox.Show(this,
            $"{AppName}\n\nA Twitch chat reader for Piper, SAPI5 and Microsoft Edge voices.\n" +
            $"Voices folder:  {_services.Paths.VoicesDir}\n",
            $"About {AppName}", MessageBoxButton.OK, MessageBoxImage.Information);

    // ---- Help --------------------------------------------------------------

    private void OnHelpDocument(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string file }) OpenHelp(file);
    }

    /// <summary>Show a Help document in its own window (several can be open).</summary>
    public void OpenHelp(string file) =>
        new MarkdownViewerDialog(HelpDocs.PathFor(_services.Paths, file)) { Owner = this }.Show();

    /// <summary>Self-test: every Help document renders and none of its
    /// links lead nowhere.</summary>
    private string RunHelpSelfTest()
    {
        var report = new System.Text.StringBuilder();
        foreach (var (_, file) in HelpDocs.All)
        {
            string path = HelpDocs.PathFor(_services.Paths, file);
            if (!File.Exists(path))
            {
                report.AppendLine($"help {file}: MISSING at {path}");
                continue;
            }
            var rendered = MarkdownRenderer.Render(File.ReadAllText(path), _ => { });
            report.AppendLine($"help {file}: blocks={rendered.Document.Blocks.Count} " +
                              $"anchors={rendered.Anchors.Count} links={rendered.Links.Count} " +
                              $"broken=[{string.Join(", ", HelpDocs.BrokenLinks(path))}]");
        }
        return report.ToString();
    }

    // ---- Export / import ---------------------------------------------------

    private const string SettingsFileFilter = "JSON files (*.json)|*.json|All files (*.*)|*.*";

    private void OnExportSettings(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export settings",
            FileName = "yacr_settings.json",
            InitialDirectory = _services.Paths.Root,
            Filter = SettingsFileFilter,
        };
        if (dialog.ShowDialog(this) != true) return;

        SaveAll(announce: false);            // export what is on screen
        try
        {
            File.WriteAllText(dialog.FileName, _services.Settings.ExportJson());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "Export error", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        Status.Show($"Exported settings to {Path.GetFileName(dialog.FileName)}", 5000);
    }

    private void OnImportSettings(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import settings",
            InitialDirectory = _services.Paths.Root,
            Filter = SettingsFileFilter,
        };
        if (dialog.ShowDialog(this) == true) ImportSettingsFile(dialog.FileName);
    }

    /// <summary>Apply a settings export on top of the current settings
    /// and refresh everything that shows them. Returns false (after
    /// saying why) when the file cannot be read.</summary>
    public bool ImportSettingsFile(string path, bool showErrors = true)
    {
        // The sliders are only written on save, close or a timer, and the
        // reload below puts every slider back to the stored value: a file
        // without "speed" (keys not in it are left alone) would otherwise
        // undo the user's unsaved slider moves.
        SaveAll(announce: false);
        try
        {
            _services.Settings.ImportJson(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                       or InvalidDataException)
        {
            if (showErrors)
                MessageBox.Show(this, ex.Message, "Import error", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        ApplySettingsToUi();
        Status.Show($"Imported settings from {Path.GetFileName(path)}", 5000);
        return true;
    }

    /// <summary>Make the controllers, both tabs and the hotkey match the
    /// settings store. An open Chat Settings dialog is closed because its
    /// pages show the old values.</summary>
    private void ApplySettingsToUi()
    {
        _services.ReloadAllFromSettings();
        TtsTabView.ReloadFromSettings();
        TwitchTabView.ReloadFromSettings();
        ApplySkipHotkey(_services.Settings.GetStr("skip_hotkey", ""));
        OpenChatSettingsDialog?.Close();
    }

    /// <summary>Self-test: export, import a changed copy, check the UI
    /// followed, then import the original to put everything back.</summary>
    private string RunExportImportSelfTest()
    {
        SaveAll(announce: false);
        string original = _services.Settings.ExportJson();
        var keys = JsonNode.Parse(original)!.AsObject().Select(kv => kv.Key).ToList();
        bool portable = !keys.Contains("window_geometry") && !keys.Contains("audio_device");

        int speedBefore = TtsTabView.SliderValues.Speed;
        int speedChanged = speedBefore == 137 ? 138 : 137;
        var changed = JsonNode.Parse(original)!.AsObject();
        changed["speed"] = speedChanged;

        string path = Path.Combine(Path.GetTempPath(), $"yacr_selftest_{Environment.ProcessId}.json");
        try
        {
            File.WriteAllText(path, changed.ToJsonString());
            bool imported = ImportSettingsFile(path, showErrors: false);
            bool applied = TtsTabView.SliderValues.Speed == speedChanged;
            File.WriteAllText(path, original);
            bool restored = ImportSettingsFile(path, showErrors: false)
                            && TtsTabView.SliderValues.Speed == speedBefore;
            File.WriteAllText(path, "[1, 2]");
            bool rejected = !ImportSettingsFile(path, showErrors: false);
            return $"export/import: keys={keys.Count} portable={portable} imported={imported} applied={applied} " +
                   $"restored={restored} rejectsNonObject={rejected}{Environment.NewLine}";
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---- Settings ---------------------------------------------------------

    private void SaveAll(bool announce)
    {
        TtsTabView.SaveSettings();
        TwitchTabView.SaveSettings();
        if (announce) Status.Show("Settings saved.", 3000);
    }

    private void OpenTtsSettings()
    {
        var dialog = new TtsSettingsDialog(_services, TtsTabView.RebuildVoiceCombo) { Owner = this };
        dialog.ShowDialog();
    }

    // ---- Chat settings ---------------------------------------------------

    /// <summary>The Chat Settings dialog while it is open, else null.</summary>
    public ChatSettingsDialog? OpenChatSettingsDialog { get; private set; }

    /// <summary>TTS-tab slider values, used as defaults for a new custom voice.</summary>
    public (int Speed, int Volume) TtsDefaults() => TtsTabView.SliderValues;

    private void OnChatSettingsMenu(object sender, RoutedEventArgs e) => OpenChatSettings();

    public void OpenChatSettings()
    {
        var dialog = new ChatSettingsDialog(_services, Status, TtsDefaults, ApplySkipHotkey) { Owner = this };
        OpenChatSettingsDialog = dialog;
        try
        {
            dialog.ShowDialog();
        }
        finally
        {
            OpenChatSettingsDialog = null;
        }
    }

    /// <summary>(Re-)register the global skip hotkey; blank disables it.</summary>
    private bool ApplySkipHotkey(string text)
    {
        if (_hotkey.Register(text, out var error)) return true;
        Status.Show($"Global hotkey '{text}' failed to register: {error}.", 8000);
        return false;
    }

    // ---- Status log ------------------------------------------------------

    public void OpenStatusLog()
    {
        if (_statusLog is { IsVisible: true })
        {
            _statusLog.BringToFront();
            return;
        }
        _statusLog = new StatusLogDialog(_services.StatusHistory) { Owner = this };
        _statusLog.Closed += (_, _) => _statusLog = null;
        _statusLog.Show();
    }

    // ---- Window geometry -------------------------------------------------

    private void RestoreGeometry()
    {
        var parts = _services.Settings.GetStr("window_geometry", "").Split(',');
        if (parts.Length != 5) return;
        var nums = new double[4];
        for (int i = 0; i < 4; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out nums[i])
                || !double.IsFinite(nums[i]))
                return;
        }
        // Checked before building the Rect: its constructor throws on a
        // negative size, which would stop the app from starting at all.
        if (nums[2] < MinWidth || nums[3] < MinHeight) return;
        var bounds = new Rect(nums[0], nums[1], nums[2], nums[3]);
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (!screen.IntersectsWith(bounds)) return;

        // A monitor that was removed or made smaller can leave the saved
        // window mostly off screen (only a sliver, or no title bar, to grab):
        // shrink it to fit and pull it back inside the screens.
        bounds.Width = Math.Max(MinWidth, Math.Min(bounds.Width, screen.Width));
        bounds.Height = Math.Max(MinHeight, Math.Min(bounds.Height, screen.Height));
        bounds.X = Math.Max(screen.Left, Math.Min(bounds.X, screen.Right - bounds.Width));
        bounds.Y = Math.Max(screen.Top, Math.Min(bounds.Y, screen.Bottom - bounds.Height));

        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = bounds.Left;
        Top = bounds.Top;
        Width = bounds.Width;
        Height = bounds.Height;
        if (parts[4] == "1") WindowState = WindowState.Maximized;
    }

    private void SaveGeometry()
    {
        var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (b.IsEmpty) return;
        int maximized = WindowState == WindowState.Maximized ? 1 : 0;
        _services.Settings.SetStr("window_geometry", string.Create(CultureInfo.InvariantCulture,
            $"{b.Left},{b.Top},{b.Width},{b.Height},{maximized}"));
    }

    private void OnWindowClosing()
    {
        SaveGeometry();
        SaveAll(announce: false);
        _hotkey.Dispose();
    }

    // ---- Dev helper: speak through the real UI path, write a report, exit --

    public async void RunSelfTestAndClose(string reportPath)
    {
        string report;
        try
        {
            report = await TtsTabView.RunSelfTestAsync();
            Tabs.SelectedIndex = 1;
            report += await TwitchTabView.RunSelfTestAsync();
            report += RunExportImportSelfTest();
            report += RunHelpSelfTest();
            bool hotkeyOk = _hotkey.Register("Ctrl+Shift+F8", out var hotkeyError);
            report += $"hotkey: registered={hotkeyOk} {hotkeyError}{Environment.NewLine}";
            ApplySkipHotkey(_services.Settings.GetStr("skip_hotkey", ""));
        }
        catch (Exception ex)
        {
            report = $"self test crashed: {ex}";
        }
        var status = string.Join(Environment.NewLine,
            _services.StatusHistory.Items.Select(i => $"[{i.Timestamp}] {i.Message}"));
        try
        {
            File.WriteAllText(reportPath, report + "--- status ---" + Environment.NewLine + status + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException)
        {
            // Close anyway: an unwritable report path must not leave the
            // automation run hanging with no window to close.
            AppLog.Error($"Self-test report could not be written to {reportPath}", ex);
        }
        Close();
    }

    // ---- Dev helper: render the window content to a PNG and exit ---------

    /// <summary>Render <paramref name="window"/>'s content to a PNG.</summary>
    private static void RenderWindow(Window window, string path)
    {
        var root = (FrameworkElement)window.Content;
        int w = Math.Max(1, (int)root.ActualWidth);
        int h = Math.Max(1, (int)root.ActualHeight);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(window.Background ?? Brushes.Black, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, w, h));
        }
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    /// <summary>Render to a PNG for the screenshot switches. A failure is
    /// logged, not thrown: the caller must still close the window, or the
    /// automation run would hang with no window to close.</summary>
    private static void TryRenderWindow(Window window, string path)
    {
        try
        {
            RenderWindow(window, path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException)
        {
            AppLog.Error($"Screenshot could not be written to {path}", ex);
        }
    }

    /// <summary>Dev helper for screenshots: sample chat lines and a neutral status bar.</summary>
    public void ShowDemo()
    {
        var t = DateTime.Today.AddHours(20).AddMinutes(14);
        string L(int s, string nick, string text, string tag = "") =>
            Yacr.Core.Chat.ChatLog.FormatLine(t.AddSeconds(s), nick, text, false, tag);
        TwitchTabView.ShowDemo("cozystreamer", "@CozyStreamer", new[]
        {
            L(0, "pixelpanda", "hi chat! just got here"),
            L(4, "nightowl_42", "that boss fight was insane"),
            L(9, "MapleMoose", "*radio* this is mission control, do you copy?"),
            L(13, "Lena Park", "hello from YouTube!", Yacr.Core.Chat.ChatLog.YouTubeTag),
            L(18, "pixelpanda", "*fart* oops"),
            L(24, "quietkoala", "gg wp, 1,000 subs soon"),
            L(31, "nightowl_42", "*voice:ryan,slow* kept you waiting, huh?"),
            L(37, "MapleMoose", "*music:sneak* sneaking past the guards..."),
            L(44, "Sam Rivera", "what game is this?", Yacr.Core.Chat.ChatLog.YouTubeTag),
            L(50, "quietkoala", "*pan:left* over here *pan:right* now over here"),
        });
        TtsTabView.SpeakText.Text = "Welcome back, everyone! *pause:0.5* Tonight we finally take on the last boss. *music:encounter*";
        Status.Show("Reading chat from Twitch and YouTube");
    }

    public void RenderToPngAndClose(string path, int tab = 0)
    {
        Tabs.SelectedIndex = Math.Clamp(tab, 0, Tabs.Items.Count - 1);
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            TryRenderWindow(this, path);
            Close();
        });
    }

    /// <summary>Dev helper: open Chat Settings on one page, render it, exit.</summary>
    public void RenderChatSettingsAndClose(string path, int page)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            var dialog = new ChatSettingsDialog(_services, Status, TtsDefaults, ApplySkipHotkey) { Owner = this };
            dialog.Show();
            dialog.SelectPage(page);
            dialog.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                TryRenderWindow(dialog, path);
                dialog.Close();
                Close();
            });
        });
    }

    /// <summary>Dev helper: show one of the small dialogs, render it, exit.</summary>
    public void RenderDialogAndClose(string path, string name)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            Window? dialog = name switch
            {
                "tts-settings" => new TtsSettingsDialog(_services, TtsTabView.RebuildVoiceCombo),
                "connections" => new ConnectionsDialog(new[] { Yacr.Core.Chat.ChatConnections.Twitch }, _ => false),
                "pool-entry" => new VoicePoolEntryDialog(_services.Voices.Voices),
                "stinger-entry" => new IntroStingerEntryDialog(_services.Soundbites.UniqueNames()),
                "stinger-entry-tts" => new IntroStingerEntryDialog(_services.Soundbites.UniqueNames(), editing: true,
                    "nosferatu", Yacr.Core.Chat.IntroStingersController.KindTts, "{nick} has entered the chat"),
                "help-quickstart" => new MarkdownViewerDialog(HelpDocs.PathFor(_services.Paths, "QUICKSTART.md")),
                "help-readme" => new MarkdownViewerDialog(HelpDocs.PathFor(_services.Paths, "README.md")),
                "help-readme-filters" => new MarkdownViewerDialog(HelpDocs.PathFor(_services.Paths, "README.md"),
                    "chat-filters"),
                "help-tags" => new MarkdownViewerDialog(HelpDocs.PathFor(_services.Paths, "InlineTags.md")),
                "help-tags-effects" => new MarkdownViewerDialog(HelpDocs.PathFor(_services.Paths, "InlineTags.md"),
                    "7-dsp-effects"),
                _ => null,
            };
            if (dialog is null)
            {
                Close();
                return;
            }
            dialog.Owner = this;
            dialog.Show();
            dialog.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                TryRenderWindow(dialog, path);
                dialog.Close();
                Close();
            });
        });
    }
}
