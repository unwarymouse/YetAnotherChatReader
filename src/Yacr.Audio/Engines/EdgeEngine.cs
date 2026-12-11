using System.Globalization;
using System.Net.WebSockets;
using Yacr.Audio.Edge;
using Yacr.Audio.Playback;
using Yacr.Core;
using Yacr.Core.Chat;
using Yacr.Core.Settings;
using Yacr.Core.Voices;

namespace Yacr.Audio.Engines;

/// <summary>Microsoft Edge's online neural voices. Needs an internet
/// connection to speak; the voice list is cached so it can be shown at
/// once. Only voices of the selected locales are listed.</summary>
public sealed class EdgeEngine : ITtsEngine
{
    public const string EngineKind = "edge";
    public const string LocalesKey = "edge_languages";

    /// <summary>A selection of just this entry means every language.</summary>
    public const string AllLocales = "*";
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan SynthTimeout = TimeSpan.FromSeconds(70);

    private readonly SettingsStore _settings;
    private readonly string _cacheFile;
    private readonly IEdgeTransport _transport;
    private readonly Func<byte[], AudioClip> _decode;
    private readonly string _cultureName;
    private readonly object _gate = new();
    private List<EdgeVoice>? _catalog;                // null until the cache file has been tried
    private bool _fetching;
    private DateTime _lastFailureUtc = DateTime.MinValue;

    public EdgeEngine(SettingsStore settings, string cacheFile, IEdgeTransport? transport = null,
        Func<byte[], AudioClip>? decode = null, string? cultureName = null)
    {
        _settings = settings;
        _cacheFile = cacheFile;
        _transport = transport ?? new EdgeTransport();
        _decode = decode ?? (bytes => AudioFiles.ReadBytes(bytes, ".mp3"));
        _cultureName = cultureName ?? CultureInfo.CurrentUICulture.Name;
    }

    public string Kind => EngineKind;
    public string LabelPrefix => "[Edge]";
    public bool IsAvailable => true;

    /// <summary>True while the voice list is being fetched.</summary>
    public bool IsFetching
    {
        get
        {
            lock (_gate) return _fetching;
        }
    }

    /// <summary>The voice list changed after a fetch, or a first fetch
    /// failed. Raised on a worker thread.</summary>
    public event Action? VoiceListChanged;

    /// <summary>Progress and failures worth showing. Raised on any thread.</summary>
    public event Action<string>? Status;

    /// <summary>The fetch in progress, or a finished task.</summary>
    public Task PendingFetch { get; private set; } = Task.CompletedTask;

    /// <summary>Every known voice, whatever the language selection.</summary>
    public IReadOnlyList<EdgeVoice> Catalog
    {
        get
        {
            lock (_gate)
            {
                if (_catalog is null)
                {
                    _catalog = new List<EdgeVoice>();
                    try
                    {
                        if (File.Exists(_cacheFile)) _catalog = EdgeVoiceCatalog.Parse(File.ReadAllText(_cacheFile));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        AppLog.Warn($"Could not read the Edge voice cache: {ex.Message}");
                    }
                }
                return _catalog;
            }
        }
    }

    /// <summary>The locales whose voices are listed: what the user
    /// chose, or a default based on the system language.</summary>
    public IReadOnlyList<string> SelectedLocales =>
        _settings.Contains(LocalesKey)
            ? _settings.LoadStringList(LocalesKey)
            : EdgeVoiceCatalog.DefaultLocales(EdgeVoiceCatalog.Locales(Catalog).Select(l => l.Locale), _cultureName);

    public void SetSelectedLocales(IEnumerable<string> locales) =>
        _settings.SaveStringList(LocalesKey, locales.Distinct(StringComparer.OrdinalIgnoreCase));

    public IReadOnlyList<VoiceInfo> Discover()
    {
        var catalog = Catalog;
        if (catalog.Count == 0)
        {
            BeginFetch(force: false);                 // the list arrives later, via VoiceListChanged
            return Array.Empty<VoiceInfo>();
        }
        var selected = new HashSet<string>(SelectedLocales, StringComparer.OrdinalIgnoreCase);
        return catalog.Where(v => selected.Contains(AllLocales) || selected.Contains(v.Locale))
            .Select(v => new VoiceInfo(EngineKind, v.ShortName, v.Label))
            .ToList();
    }

    public VoiceInfo? FindUnlisted(string id) =>
        Catalog.FirstOrDefault(v => string.Equals(v.ShortName, id, StringComparison.Ordinal)) is { } v
            ? new VoiceInfo(EngineKind, v.ShortName, v.Label)
            : null;

    /// <summary>Fetch the voice list again in the background.</summary>
    public void RefreshVoiceList() => BeginFetch(force: true);

    private void BeginFetch(bool force)
    {
        lock (_gate)
        {
            if (_fetching) return;
            if (!force && DateTime.UtcNow - _lastFailureUtc < RetryAfterFailure) return;
            _fetching = true;
            PendingFetch = Task.Run(FetchAsync);
        }
    }

    private async Task FetchAsync()
    {
        Status?.Invoke("Loading Edge voice list...");
        bool changed = false;
        try
        {
            using var timeout = new CancellationTokenSource(FetchTimeout);
            string json = await _transport.FetchVoiceListJsonAsync(timeout.Token).ConfigureAwait(false);
            var voices = EdgeVoiceCatalog.Parse(json);
            if (voices.Count == 0) throw new InvalidDataException("the service did not return a voice list");

            lock (_gate)
            {
                changed = _catalog is null || !_catalog.SequenceEqual(voices);
                _catalog = voices;
                _lastFailureUtc = DateTime.MinValue;
            }

            // The cache only speeds up the next start: failing to write it
            // must not throw away the list just fetched.
            try
            {
                string tmp = _cacheFile + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, _cacheFile, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn($"Could not save the Edge voice cache: {ex.Message}");
            }
        }
        catch (Exception ex)
        {
            // Any failure (also e.g. a reply in an unknown charset) counts
            // as a failed fetch: otherwise the UI would wait on "Loading"
            // and every discovery would fetch again at once.
            lock (_gate) _lastFailureUtc = DateTime.UtcNow;
            changed = Catalog.Count == 0;             // let the UI stop saying "Loading"
            string reason = ex is OperationCanceledException ? "the request timed out" : ex.Message;
            AppLog.Warn($"Edge voice list fetch failed: {reason}");
            Status?.Invoke($"Edge voice list could not be loaded: {reason}");
        }
        finally
        {
            lock (_gate) _fetching = false;
        }
        if (changed) VoiceListChanged?.Invoke();
    }

    public AudioClip? Synth(string text, VoiceInfo voice, int sliderSpeed)
    {
        string serverName = EdgeProtocol.ServerVoiceName(voice.Id)
            ?? throw new InvalidOperationException($"'{voice.Id}' is not an Edge voice name.");
        var pieces = EdgeProtocol.SplitText(text);
        if (pieces.Count == 0) return null;
        string rate = EdgeProtocol.SliderToRate(sliderSpeed);

        using var mp3 = new MemoryStream();
        try
        {
            foreach (string piece in pieces)
            {
                using var timeout = new CancellationTokenSource(SynthTimeout);
                // Synth runs on the speak worker's own thread, so blocking here is fine.
                byte[] audio = Task.Run(() => _transport.SynthesizeAsync(serverName, rate, piece, timeout.Token))
                    .GetAwaiter().GetResult();
                mp3.Write(audio);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or WebSocketException or OperationCanceledException
                                       or IOException or InvalidDataException)
        {
            string reason = ex is OperationCanceledException ? "the request timed out" : ex.Message;
            throw new InvalidOperationException($"Edge voice failed (it needs an internet connection): {reason}", ex);
        }
        return mp3.Length == 0 ? null : _decode(mp3.ToArray());
    }

    public void Dispose() => _transport.Dispose();
}
