using System.Windows;
using System.Windows.Controls;
using Yacr.Audio.Edge;
using Yacr.Audio.Engines;

namespace Yacr.App.Dialogs;

/// <summary>Which voice categories appear in the Main Voice dropdown,
/// and which language of Edge voices is listed.</summary>
public partial class TtsSettingsDialog : Window
{
    private readonly AppServices _services;
    private readonly Action _onChanged;
    private bool _loading;
    private bool _rebuildingLanguages;

    public TtsSettingsDialog(AppServices services, Action onChanged)
    {
        _services = services;
        _onChanged = onChanged;
        _loading = true;
        InitializeComponent();
        PiperCheck.IsChecked = services.Voices.IsShown(PiperEngine.EngineKind);
        SapiCheck.IsChecked = services.Voices.IsShown(SapiEngine.EngineKind);
        EdgeCheck.IsChecked = services.Voices.IsShown(EdgeEngine.EngineKind);
        RebuildEdgeLanguages();
        _loading = false;

        // The Edge voice list may land while the dialog is open.
        Action onListChanged = () => Dispatcher.BeginInvoke(RebuildEdgeLanguages);
        services.Edge.VoiceListChanged += onListChanged;
        Closed += (_, _) => services.Edge.VoiceListChanged -= onListChanged;
    }

    private void OnPiperToggled(object sender, RoutedEventArgs e) =>
        Toggle(PiperEngine.EngineKind, PiperCheck.IsChecked == true);

    private void OnSapiToggled(object sender, RoutedEventArgs e) =>
        Toggle(SapiEngine.EngineKind, SapiCheck.IsChecked == true);

    private void OnEdgeToggled(object sender, RoutedEventArgs e)
    {
        Toggle(EdgeEngine.EngineKind, EdgeCheck.IsChecked == true);
        if (!_loading) RebuildEdgeLanguages();
    }

    private void Toggle(string kind, bool on)
    {
        if (_loading) return;
        _services.Voices.SetShown(kind, on);
        _onChanged();
    }

    // ---- Edge language ---------------------------------------------------

    /// <summary>One entry of the Edge language dropdown and the locale
    /// selection it stands for (null for a placeholder).</summary>
    public sealed record LanguageItem(string Text, IReadOnlyList<string>? Locales);

    private static string VoiceCount(int n) => $"{n} voice{(n == 1 ? "" : "s")}";

    /// <summary>Fill the Edge language dropdown from the engine's voice
    /// list and select the saved choice. Hidden when Edge voices are off.</summary>
    private void RebuildEdgeLanguages()
    {
        bool shown = _services.Voices.IsShown(EdgeEngine.EngineKind);
        EdgeLanguagePanel.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (!shown) return;

        var locales = EdgeVoiceCatalog.Locales(_services.Edge.Catalog);
        var selected = _services.Edge.SelectedLocales;
        var items = new List<LanguageItem>();
        LanguageItem? current;
        if (locales.Count == 0)
        {
            current = new LanguageItem(_services.Edge.IsFetching
                ? "Loading the voice list... (needs internet)"
                : "Voice list not loaded (needs internet). Press Refresh on the TTS tab to try again.", null);
            items.Add(current);
        }
        else
        {
            var all = new LanguageItem($"All languages  —  {VoiceCount(locales.Sum(l => l.Count))}",
                new[] { EdgeEngine.AllLocales });
            items.Add(all);
            items.AddRange(locales.Select(l => new LanguageItem($"{l.Name}  —  {VoiceCount(l.Count)}", new[] { l.Locale })));

            current = selected.Contains(EdgeEngine.AllLocales)
                ? all
                : selected.Count == 1
                    ? items.FirstOrDefault(i => string.Equals(i.Locales![0], selected[0], StringComparison.OrdinalIgnoreCase))
                    : null;
            if (current is null)
            {
                // A selection the dropdown cannot express as one entry
                // (several languages, or one no longer offered): keep it.
                current = new LanguageItem(
                    selected.Count == 0 ? "(No language)" : $"({string.Join(", ", selected)})", selected.ToList());
                items.Insert(0, current);
            }
        }

        _rebuildingLanguages = true;
        EdgeLanguageCombo.ItemsSource = items;
        EdgeLanguageCombo.SelectedItem = current;
        EdgeLanguageCombo.IsEnabled = locales.Count > 0;
        _rebuildingLanguages = false;
    }

    private void OnEdgeLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _rebuildingLanguages) return;
        if (EdgeLanguageCombo.SelectedItem is not LanguageItem { Locales: { } locales }) return;
        _services.Edge.SetSelectedLocales(locales);
        _services.Voices.Refresh();
        _onChanged();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
