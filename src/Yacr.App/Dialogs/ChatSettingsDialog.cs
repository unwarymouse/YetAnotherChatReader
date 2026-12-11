using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Yacr.App.Dialogs;

/// <summary>Chat Settings: a section list on the left, the selected
/// section's page on the right.</summary>
public sealed class ChatSettingsDialog : Window
{
    public static readonly string[] SectionNames =
    {
        "Filters", "Emotes", "Blocked words", "Replace name", "Replaced words",
        "Pronunciation", "Custom voices", "setVoice Pool", "Soundbites", "Soundbite Control", "Music",
        "Inline Presets", "Intro Stingers", "Mute", "Other",
    };

    private readonly ListBox _sidebar = new() { Width = 200, BorderThickness = new Thickness(0) };
    private readonly ContentControl _content = new() { Margin = new Thickness(16, 12, 16, 12) };
    private readonly List<FrameworkElement> _pages = new();

    public ChatSettingsDialog(AppServices services, StatusBarService status,
        Func<(int Speed, int Volume)> ttsDefaults, Func<string, bool> applySkipHotkey)
    {
        Services = services;
        Status = status;
        TtsDefaults = ttsDefaults;
        ApplySkipHotkey = applySkipHotkey;

        Title = "Chat Settings";
        Width = 800;
        Height = 640;
        MinWidth = 640;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var cf = services.ChatFilter;
        _pages.Add(ChatSettingsPages.Filters(this));
        _pages.Add(ChatSettingsPages.Emotes(this));
        _pages.Add(ChatSettingsPages.Blocked(this));
        _pages.Add(ChatSettingsPages.PairList(this, ChatSettingsPages.ReplaceName,
            cf.NameReplacements, cf.SaveNameReplacements));
        _pages.Add(ChatSettingsPages.PairList(this, ChatSettingsPages.ReplacedWords,
            cf.Replacements, cf.SaveReplacements));
        _pages.Add(ChatSettingsPages.PairList(this, ChatSettingsPages.PronunciationKind,
            cf.Pronunciations, cf.SavePronunciations));
        _pages.Add(ChatSettingsPages.CustomVoices(this));
        _pages.Add(ChatSettingsPages.VoicePool(this));
        _pages.Add(ChatSettingsPages.Soundbites(this));
        _pages.Add(ChatSettingsPages.SoundbiteControl(this));
        _pages.Add(ChatSettingsPages.Music(this));
        _pages.Add(ChatSettingsPages.InlinePresets(this));
        _pages.Add(ChatSettingsPages.IntroStingers(this));
        _pages.Add(ChatSettingsPages.Mute(this));
        _pages.Add(ChatSettingsPages.Other(this));

        // The form pages do not fit a smaller window (Other is over 500
        // pixels tall; the minimum size leaves about 300, and its longest
        // rows are wider than the minimum width): let them scroll instead
        // of cutting off their last rows, the skip hotkey among them. The
        // list pages already shrink their lists.
        for (int i = 0; i < _pages.Count; i++)
        {
            if (_pages[i] is StackPanel form)
                _pages[i] = new ScrollViewer
                {
                    Content = form,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                };
        }

        foreach (var name in SectionNames)
            _sidebar.Items.Add(new ListBoxItem { Content = name, Padding = new Thickness(12, 8, 12, 8) });
        _sidebar.SelectionChanged += (_, _) =>
        {
            if (_sidebar.SelectedIndex >= 0) _content.Content = _pages[_sidebar.SelectedIndex];
        };

        var close = new Button { Content = "Close", MinWidth = 80, IsCancel = true, IsDefault = true };
        close.Click += (_, _) => Close();
        var bar = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(12, 8, 12, 8),
            Child = new DockPanel { LastChildFill = false, Children = { close } },
        };
        DockPanel.SetDock(close, Dock.Right);

        var sidebarBorder = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = _sidebar,
        };

        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom);
        DockPanel.SetDock(sidebarBorder, Dock.Left);
        root.Children.Add(bar);
        root.Children.Add(sidebarBorder);
        root.Children.Add(_content);
        Content = root;

        _sidebar.SelectedIndex = 0;
        services.Chat.EmoteStatusChanged += OnEmoteStatusChanged;
        Closed += (_, _) => services.Chat.EmoteStatusChanged -= OnEmoteStatusChanged;
    }

    internal AppServices Services { get; }
    internal StatusBarService Status { get; }
    internal Func<(int Speed, int Volume)> TtsDefaults { get; }
    internal Func<string, bool> ApplySkipHotkey { get; }

    // Hooks the pages fill in so the main window can refresh them.
    internal TextBlock EmoteStatusLabel { get; } = new()
    {
        Opacity = 0.65,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(6, 0, 0, 0),
    };
    internal ListPage? BlockedPage { get; set; }
    internal Action RefreshCustomVoicesAction { get; set; } = () => { };
    internal Action RefreshSoundbitesAction { get; set; } = () => { };
    internal Action RefreshMusicAction { get; set; } = () => { };

    public int PageCount => _pages.Count;

    public void SelectPage(int index) => _sidebar.SelectedIndex = Math.Clamp(index, 0, _pages.Count - 1);

    public void SetEmoteStatus(string text) => EmoteStatusLabel.Text = text;

    public void RefreshCustomVoices() => RefreshCustomVoicesAction();

    /// <summary>Re-read the soundbites folder (files added or removed).</summary>
    public void RefreshSoundbites() => RefreshSoundbitesAction();

    /// <summary>Re-read the music folder.</summary>
    public void RefreshMusic() => RefreshMusicAction();

    /// <summary>Show a word that was blocked from the chat log's right-click menu.</summary>
    public void AddBlockedWord(string word) => BlockedPage?.Add(word);

    private void OnEmoteStatusChanged(string text)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnEmoteStatusChanged(text));
            return;
        }
        SetEmoteStatus(text);
    }
}
