using Yacr.Core.Settings;

namespace Yacr.Core.Voices;

/// <summary>Voice discovery across engines plus the per-engine visibility
/// toggles. Knows nothing about UI widgets.</summary>
public sealed class VoiceController
{
    private readonly SettingsStore _settings;
    private readonly List<ITtsEngine> _engines;

    public VoiceController(SettingsStore settings, IEnumerable<ITtsEngine> engines, string voicesDir)
    {
        _settings = settings;
        _engines = engines.ToList();
        VoicesDir = voicesDir;
    }

    /// <summary>Folder Piper voices are read from (for status messages).</summary>
    public string VoicesDir { get; }

    public IReadOnlyList<ITtsEngine> Engines => _engines;

    /// <summary>Result of the most recent <see cref="Refresh"/>.</summary>
    public IReadOnlyList<VoiceInfo> Voices { get; private set; } = Array.Empty<VoiceInfo>();

    private static string ShowKey(string kind) => $"show_{kind}_voices";

    public bool IsShown(string kind) => _settings.GetBool(ShowKey(kind), true);

    public void SetShown(string kind, bool on)
    {
        _settings.SetBool(ShowKey(kind), on);
        Refresh();
    }

    public IReadOnlyList<VoiceInfo> Refresh()
    {
        var voices = new List<VoiceInfo>();
        foreach (var engine in _engines)
        {
            if (!IsShown(engine.Kind) || !engine.IsAvailable) continue;
            try
            {
                voices.AddRange(engine.Discover());
            }
            catch (Exception ex)
            {
                AppLog.Error($"Voice discovery failed for {engine.Kind}", ex);
            }
        }
        Voices = voices;
        return voices;
    }

    public ITtsEngine? EngineFor(string kind) =>
        _engines.FirstOrDefault(e => e.Kind == kind);

    public VoiceInfo? FindById(string? voiceId)
    {
        if (string.IsNullOrEmpty(voiceId)) return null;
        var (kind, id) = VoiceIds.Parse(voiceId);
        var listed = Voices.FirstOrDefault(v => v.Kind == kind && v.Id == id);
        if (listed != null) return listed;
        // Hiding an engine turns its voices off; a narrower Edge language
        // choice only shortens the list.
        return EngineFor(kind) is { } engine && IsShown(kind) && engine.IsAvailable
            ? engine.FindUnlisted(id)
            : null;
    }

    /// <summary>Match a chatter-typed voice name. First hit wins:
    /// exact id, exact label without decorations, label substring,
    /// id substring. All case-insensitive.</summary>
    public VoiceInfo? FindByChatName(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        var q = query.Trim().ToLowerInvariant();

        return Voices.FirstOrDefault(v => v.Id.ToLowerInvariant() == q)
            ?? Voices.FirstOrDefault(v => StripLabelDecorations(v.Label).ToLowerInvariant() == q)
            ?? Voices.FirstOrDefault(v => v.Label.ToLowerInvariant().Contains(q))
            ?? Voices.FirstOrDefault(v => v.Id.ToLowerInvariant().Contains(q));
    }

    /// <summary>Drop the leading <c>[XXX] </c> tag and the trailing
    /// <c>(language)</c> annotation.</summary>
    public static string StripLabelDecorations(string label)
    {
        var s = label;
        if (s.StartsWith('[') && s.Contains(']'))
            s = s[(s.IndexOf(']') + 1)..].Trim();
        int paren = s.LastIndexOf('(');
        if (paren >= 0)
            s = s[..paren].Trim();
        return s;
    }

    public IReadOnlyDictionary<string, int> CountByKind() =>
        Voices.GroupBy(v => v.Kind).ToDictionary(g => g.Key, g => g.Count());

    public void SaveSelected(VoiceInfo? voice)
    {
        if (voice is null) return;
        _settings.SetStr("voice_name", voice.FullId);
    }
}
