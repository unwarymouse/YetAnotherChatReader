using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Yacr.Audio.Engines;
using Yacr.Audio.Playback;
using Yacr.Core;
using Yacr.Core.Voices;

namespace Yacr.App.Tabs;

public partial class TtsTab : UserControl
{
    private static readonly VoiceInfo NoVoicesItem = new("", "", "(no voices found)");

    private AppServices _services = null!;
    private StatusBarService _status = null!;
    private Action _openStatusLog = () => { };
    private Action _openTtsSettings = () => { };
    private IReadOnlyList<AudioDeviceInfo> _devices = Array.Empty<AudioDeviceInfo>();
    private readonly HashSet<int> _testSeqs = new();
    private bool _loading = true;       // suppress change handlers during setup
    private bool _rebuilding;           // suppress voice persistence while repopulating

    public TtsTab()
    {
        InitializeComponent();
    }

    public void Initialize(AppServices services, StatusBarService status,
        Action openStatusLog, Action openTtsSettings)
    {
        _services = services;
        _status = status;
        _openStatusLog = openStatusLog;
        _openTtsSettings = openTtsSettings;

        SpeedSlider.Value = Math.Clamp(services.Settings.GetInt("speed", 100), 50, 200);
        VolumeSlider.Value = Math.Clamp(services.Settings.GetInt("volume", 100), 1, 200);
        UseChatFiltersCheck.IsChecked = services.Settings.GetBool("test_use_chat_filters", false);
        LoadAudioDevices();
        _loading = false;

        services.Speaker.ItemDone += seq => Dispatcher.BeginInvoke(() => OnItemDone(seq));
        services.Speaker.Failed += msg =>
        {
            AppLog.Error(msg);
            _status.Show($"Chat speak: {msg}");
        };
        services.Speaker.Dropped += n => _status.Show(
            $"Chat queue full -- dropped {n} oldest message{(n != 1 ? "s" : "")} to stay current", 4000);
        services.Speaker.Status += (message, timeout) => _status.Show(message, timeout);
        services.Watcher.Changed += dirs => Dispatcher.BeginInvoke(() => OnFoldersChanged(dirs));
        // The Edge voice list is fetched in the background; show it when it lands.
        services.Edge.VoiceListChanged += () => Dispatcher.BeginInvoke(RefreshVoices);
        services.Edge.Status += message => _status.Show(message, 6000);

        RefreshVoices();
    }

    // ---- Voices ----------------------------------------------------------

    /// <summary>The voice in use. While the filter hides it the combo
    /// shows no selection, but the voice stays in use.</summary>
    public VoiceInfo? CurrentVoice =>
        VoiceCombo.SelectedItem is VoiceInfo v && v.Kind.Length > 0 ? v : _chosen;

    private VoiceInfo? _chosen;          // the last voice picked or loaded

    /// <summary>Current Speed (50-200) and Volume (1-100) slider values.</summary>
    public (int Speed, int Volume) SliderValues => ((int)SpeedSlider.Value, (int)VolumeSlider.Value);

    private void RefreshVoices()
    {
        _services.Voices.Refresh();
        RebuildVoiceCombo();
    }

    /// <summary>Repopulate the Main Voice dropdown from the controller's
    /// current voice list and restore the saved selection.</summary>
    public void RebuildVoiceCombo()
    {
        RebuildVoiceList();
    }

    // ---- Voice list ------------------------------------------------------

    private void RebuildVoiceList()
    {
        var voices = _services.Voices.Voices;
        var dir = _services.Voices.VoicesDir;
        if (voices.Count == 0)
        {
            _rebuilding = true;
            _chosen = null;
            VoiceCombo.ItemsSource = new[] { NoVoicesItem };
            VoiceCombo.SelectedIndex = 0;
            VoiceCombo.IsEnabled = false;
            _rebuilding = false;
            _status.Show($"No voices available. Add .onnx files to {dir} or enable SAPI5 / Edge in Settings.");
            return;
        }

        VoiceCombo.IsEnabled = true;
        ApplyVoiceFilter(preferredId: _services.Settings.GetStr("voice_name", ""));

        var counts = _services.Voices.CountByKind();
        var parts = new List<string> { $"{counts.GetValueOrDefault(PiperEngine.EngineKind)} Piper" };
        if (counts.GetValueOrDefault(SapiEngine.EngineKind) > 0)
            parts.Add($"{counts[SapiEngine.EngineKind]} SAPI");
        if (counts.GetValueOrDefault(EdgeEngine.EngineKind) > 0)
            parts.Add($"{counts[EdgeEngine.EngineKind]} Edge");
        _status.Show($"Found {string.Join(" + ", parts)} voice(s) in {dir}");
    }

    /// <summary>Show only voices whose label contains the filter text
    /// (case-insensitive), keeping the selection when it is still visible.</summary>
    private void ApplyVoiceFilter(string? preferredId = null)
    {
        var voices = _services.Voices.Voices;
        if (voices.Count == 0) return;
        var filter = VoiceFilter.Text.Trim().ToLowerInvariant();
        var keepId = string.IsNullOrEmpty(preferredId) ? CurrentVoice?.FullId : preferredId;
        var kept = keepId is null ? null : voices.FirstOrDefault(v => v.FullId == keepId);

        var visible = voices
            .Where(v => filter.Length == 0 || v.Label.ToLowerInvariant().Contains(filter))
            .ToList();

        _rebuilding = true;
        VoiceCombo.ItemsSource = visible;
        var keep = keepId is null ? null : visible.FirstOrDefault(v => v.FullId == keepId);
        if (keep != null) VoiceCombo.SelectedItem = keep;
        else if (kept != null && filter.Length > 0) VoiceCombo.SelectedItem = null;   // hidden, still in use
        else if (visible.Count > 0) VoiceCombo.SelectedIndex = 0;
        _chosen = keep ?? (filter.Length > 0 ? kept : null) ?? (VoiceCombo.SelectedItem as VoiceInfo);
        _rebuilding = false;
    }

    private void OnVoiceFilterChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        ApplyVoiceFilter();
    }

    private void OnVoiceSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _rebuilding) return;
        if (VoiceCombo.SelectedItem is VoiceInfo picked) _chosen = picked;
        _services.Voices.SaveSelected(CurrentVoice);
    }

    private void OnRefresh(object sender, RoutedEventArgs e)
    {
        if (_services.Voices.IsShown(EdgeEngine.EngineKind)) _services.Edge.RefreshVoiceList();
        RefreshVoices();
    }

    private void OnSettings(object sender, RoutedEventArgs e) => _openTtsSettings();

    private void OnStatusLog(object sender, RoutedEventArgs e) => _openStatusLog();

    private void OnUseChatFiltersChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _services.Settings.SetBool("test_use_chat_filters", UseChatFiltersCheck.IsChecked == true);
    }

    /// <summary>Hot reload: refresh whatever depends on a changed folder.</summary>
    private void OnFoldersChanged(IReadOnlyCollection<string> dirs)
    {
        bool Changed(string dir) => dirs.Contains(dir, StringComparer.OrdinalIgnoreCase);
        var dialog = (Window.GetWindow(this) as MainWindow)?.OpenChatSettingsDialog;

        if (Changed(_services.Paths.VoicesDir))
        {
            RefreshVoices();
            _status.Show("Voices folder updated -- voice list refreshed.", 4000);
        }
        if (Changed(_services.Paths.MusicDir))
        {
            _services.Music.ClearCache();      // files may have been replaced
            dialog?.RefreshMusic();
            _status.Show("Music folder updated.", 4000);
        }
        if (Changed(_services.Paths.SoundbitesDir))
        {
            dialog?.RefreshSoundbites();
            _status.Show("Soundbites folder updated.", 4000);
        }
    }

    // ---- Text ------------------------------------------------------------

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (CharLabel != null)
            CharLabel.Text = string.Create(CultureInfo.InvariantCulture,
                $"{SpeakText.Text.Length:N0} characters");
    }

    // ---- Audio device ----------------------------------------------------

    private void LoadAudioDevices()
    {
        _devices = AudioDevices.List();
        AudioCombo.ItemsSource = _devices;
        int index = 0;
        var saved = _services.Settings.GetStr("audio_device", "");
        if (saved.Length > 0)
        {
            int found = _devices.ToList().FindIndex(d => d.Name == saved);
            if (found >= 0) index = found;
            else AppLog.Warn($"Saved audio device '{saved}' not found -- using system default.");
        }
        AudioCombo.SelectedIndex = index;
        _services.SetOutputDevice(_devices[index].Id);
    }

    private void OnAudioDeviceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || AudioCombo.SelectedItem is not AudioDeviceInfo device) return;
        _services.Settings.SetStr("audio_device", device.Id.Length == 0 ? "" : device.Name);
        _services.SetOutputDevice(device.Id);
        _status.Show($"Audio output: {device.Name}", 3000);
    }

    // ---- Sliders ---------------------------------------------------------

    private void OnSpeedChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SpeedLabel != null)
            SpeedLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{e.NewValue / 100:0.00}x");
    }

    private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VolumeLabel != null)
            VolumeLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{(int)e.NewValue}%");
    }

    /// <summary>Re-read sliders, the chat-style switch and the voice list
    /// after a settings import.</summary>
    public void ReloadFromSettings()
    {
        _loading = true;
        SpeedSlider.Value = Math.Clamp(_services.Settings.GetInt("speed", 100), 50, 200);
        VolumeSlider.Value = Math.Clamp(_services.Settings.GetInt("volume", 100), 1, 200);
        UseChatFiltersCheck.IsChecked = _services.Settings.GetBool("test_use_chat_filters", false);
        _loading = false;
        RefreshVoices();
    }

    /// <summary>Persist speed and volume. The voice is saved when it is
    /// picked: saving it here would replace a saved voice that is missing
    /// for now (engine off, offline, file moved) with the stand-in that
    /// was selected in its place.</summary>
    public void SaveSettings()
    {
        _services.Settings.SetInt("speed", (int)SpeedSlider.Value);
        _services.Settings.SetInt("volume", (int)VolumeSlider.Value);
    }

    // ---- Test / Stop -----------------------------------------------------

    private void OnTest(object sender, RoutedEventArgs e)
    {
        // Stop mode: a test is in flight, so a click cancels it.
        if (_testSeqs.Count > 0)
        {
            _services.Speaker.CancelItems(_testSeqs.ToArray());
            // Cancelling queue items does not stop music that already started.
            _services.MusicMixer.ClearMusic(force: true);
            return;
        }

        var owner = Window.GetWindow(this);
        if (_services.Voices.Voices.Count == 0)
        {
            MessageBox.Show(owner,
                $"No voices available. Drop Piper .onnx files into {_services.Voices.VoicesDir} " +
                "or enable SAPI5 in TTS Settings.",
                "No voices", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var text = SpeakText.Text.Trim();
        if (text.Length == 0)
        {
            MessageBox.Show(owner, "Please type something in the 'Text to speak' field.",
                "No text", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var voice = CurrentVoice;
        if (voice is null)
        {
            MessageBox.Show(owner, "Please select a voice.",
                "No voice", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        int speed = (int)SpeedSlider.Value;
        double volume = VolumeSlider.Value / 100.0;
        _testSeqs.Clear();

        if (UseChatFiltersCheck.IsChecked == true)
        {
            var result = _services.Chat.EnqueueChatStyleTest(text, voice, speed, volume);
            foreach (var notice in result.Notices) _status.Show(notice, 4000);
            if (result.Seqs.Count == 0)
            {
                _status.Show("Test: nothing left to play after filtering.", 5000);
                return;
            }
            foreach (int seq in result.Seqs) _testSeqs.Add(seq);
            _status.Show($"Testing {result.LineCount} chat-style line(s) with {voice.Label}...");
        }
        else
        {
            _testSeqs.Add(_services.Speaker.Enqueue(text, voice, speed, volume));
            _status.Show($"Testing TTS with {voice.Label}...");
        }
        TestButton.Content = "Stop";
    }

    private void OnItemDone(int seq)
    {
        if (_testSeqs.Remove(seq) && _testSeqs.Count == 0)
            TestButton.Content = "Test";
    }

    // ---- Dev helper ------------------------------------------------------

    /// <summary>Drive the real Test button once per engine and report what
    /// happened. Used by the <c>--selftest</c> launch switch; restores the
    /// user's voice, text and volume afterwards.</summary>
    public async Task<string> RunSelfTestAsync()
    {
        var report = new System.Text.StringBuilder();
        var savedVoice = CurrentVoice;
        var savedText = SpeakText.Text;
        double savedVolume = VolumeSlider.Value;
        VoiceFilter.Text = "";
        VolumeSlider.Value = 15;
        // The Edge list may still be arriving on a first run.
        var edgeWait = System.Diagnostics.Stopwatch.StartNew();
        while (_services.Voices.IsShown(EdgeEngine.EngineKind)
               && _services.Voices.Voices.All(v => v.Kind != EdgeEngine.EngineKind)
               && edgeWait.Elapsed < TimeSpan.FromSeconds(20))
            await Task.Delay(100);
        report.AppendLine($"edge list: catalog={_services.Edge.Catalog.Count} " +
                          $"languages={string.Join(",", _services.Edge.SelectedLocales)} " +
                          $"listed={_services.Voices.Voices.Count(v => v.Kind == EdgeEngine.EngineKind)}");

        foreach (var kind in new[] { PiperEngine.EngineKind, SapiEngine.EngineKind, EdgeEngine.EngineKind })
        {
            var voice = _services.Voices.Voices.FirstOrDefault(v => v.Kind == kind);
            if (voice is null)
            {
                report.AppendLine($"{kind}: no voice available");
                continue;
            }
            VoiceCombo.SelectedItem = voice;
            SpeakText.Text = "Self test.";
            var clock = System.Diagnostics.Stopwatch.StartNew();
            OnTest(this, new RoutedEventArgs());
            bool started = Equals(TestButton.Content, "Stop");
            while (Equals(TestButton.Content, "Stop") && clock.Elapsed < TimeSpan.FromSeconds(30))
                await Task.Delay(50);
            bool finished = Equals(TestButton.Content, "Test");
            report.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{kind}: voice={voice.Label} started={started} finished={finished} seconds={clock.Elapsed.TotalSeconds:F1}"));
        }

        // With no voices, Test only shows a message box, which would stall
        // the automated run until someone dismisses it.
        if (_services.Voices.Voices.Count == 0)
            report.AppendLine("chat-style tags, stop: skipped (no voices)");
        else
        {
            // Chat-style test: each line is a message; inline tags are acted on.
            bool savedChatStyle = UseChatFiltersCheck.IsChecked == true;
            bool savedSoundbites = _services.Soundbites.Enabled;
            _services.Soundbites.SetEnabled(true);
            UseChatFiltersCheck.IsChecked = true;
            SpeakText.Text = "*slow* tagged line one\n*radio,pan:left* line two *pause:0.2* done\nsee http://x.example/y";
            var tagClock = System.Diagnostics.Stopwatch.StartNew();
            OnTest(this, new RoutedEventArgs());
            bool tagStarted = Equals(TestButton.Content, "Stop");
            while (Equals(TestButton.Content, "Stop") && tagClock.Elapsed < TimeSpan.FromSeconds(40))
                await Task.Delay(50);
            report.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"chat-style tags: started={tagStarted} finished={Equals(TestButton.Content, "Test")} seconds={tagClock.Elapsed.TotalSeconds:F1}"));
            _services.Soundbites.SetEnabled(savedSoundbites);

            // Stop: a long text must end promptly when the button is clicked
            // again. Read as typed: the chat word limit would drop it, and the
            // second click would then start a test instead of stopping one.
            UseChatFiltersCheck.IsChecked = false;
            SpeakText.Text = string.Join(" ", Enumerable.Repeat("This sentence keeps the voice busy.", 12));
            OnTest(this, new RoutedEventArgs());
            await Task.Delay(1500);
            bool wasPlaying = Equals(TestButton.Content, "Stop");
            var stopClock = System.Diagnostics.Stopwatch.StartNew();
            OnTest(this, new RoutedEventArgs());
            while (Equals(TestButton.Content, "Stop") && stopClock.Elapsed < TimeSpan.FromSeconds(10))
                await Task.Delay(20);
            report.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"stop: wasPlaying={wasPlaying} stopped={Equals(TestButton.Content, "Test")} seconds={stopClock.Elapsed.TotalSeconds:F2}"));
            UseChatFiltersCheck.IsChecked = savedChatStyle;
            _services.Settings.SetBool("test_use_chat_filters", savedChatStyle);
        }

        // Filter narrows the dropdown.
        VoiceFilter.Text = "sapi";
        report.AppendLine($"filter 'sapi': {VoiceCombo.Items.Count} item(s), first={(VoiceCombo.Items.Count > 0 ? ((VoiceInfo)VoiceCombo.Items[0]!).Label : "-")}");
        VoiceFilter.Text = "";

        // Engine toggle hides and restores SAPI voices.
        bool sapiWasShown = _services.Voices.IsShown(SapiEngine.EngineKind);
        _services.Voices.SetShown(SapiEngine.EngineKind, false);
        RebuildVoiceCombo();
        int withoutSapi = VoiceCombo.Items.Cast<VoiceInfo>().Count(v => v.Kind == SapiEngine.EngineKind);
        _services.Voices.SetShown(SapiEngine.EngineKind, true);
        RebuildVoiceCombo();
        int withSapi = VoiceCombo.Items.Cast<VoiceInfo>().Count(v => v.Kind == SapiEngine.EngineKind);
        _services.Voices.SetShown(SapiEngine.EngineKind, sapiWasShown);
        RebuildVoiceCombo();
        report.AppendLine($"sapi toggle: hidden={withoutSapi} shown={withSapi}");

        SpeakText.Text = savedText;
        VolumeSlider.Value = savedVolume;
        if (savedVoice != null) VoiceCombo.SelectedItem = savedVoice;
        return report.ToString();
    }
}
