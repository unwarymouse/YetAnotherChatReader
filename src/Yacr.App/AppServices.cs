using System.IO;
using Yacr.Audio.Chat;
using Yacr.Audio.Engines;
using Yacr.Audio.Music;
using Yacr.Audio.Playback;
using Yacr.Core;
using Yacr.Core.Chat;
using Yacr.Core.InlineTags;
using Yacr.Core.Settings;
using Yacr.Core.Soundbites;
using Yacr.Core.Twitch;
using Yacr.Core.Voices;
using Yacr.Core.YouTube;

namespace Yacr.App;

/// <summary>Composition root: every long-lived non-UI object.</summary>
public sealed class AppServices : IDisposable
{
    public AppServices()
    {
        Paths = AppPaths.Find(AppContext.BaseDirectory);
        Paths.EnsureFolders();

        if (!File.Exists(Paths.SettingsFile) && File.Exists(Paths.DefaultSettingsFile))
        {
            try { File.Copy(Paths.DefaultSettingsFile, Paths.SettingsFile); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn($"Default settings could not be copied: {ex.Message}");
            }
        }
        Settings = new SettingsStore(Paths.SettingsFile);
        if (Settings.LoadWarning is { } warning) AppLog.Warn(warning);

        StatusHistory = new StatusHistory();

        Edge = new EdgeEngine(Settings, Paths.EdgeVoiceCacheFile);
        var engines = new ITtsEngine[] { new PiperEngine(Paths.VoicesDir), new SapiEngine(), Edge };
        Voices = new VoiceController(Settings, engines, Paths.VoicesDir);

        Output = new WasapiAudioOutput();
        MusicMixer = new MusicMixer();
        Speaker = new SpeakWorker(Voices.EngineFor, Output) { MusicMixer = MusicMixer };
        Speaker.Start();

        Watcher = new DebouncedFolderWatcher(500);
        Watcher.Watch(Paths.VoicesDir, recursive: true);
        Watcher.Watch(Paths.SoundbitesDir);
        Watcher.Watch(Paths.MusicDir);

        ChatFilter = new ChatFilterPipeline(Settings);
        Twitch = new TwitchChatController(Settings);
        YouTube = new YouTubeChatController(Settings);
        Soundbites = new SoundbitesController(Settings, Paths.SoundbitesDir);
        Presets = new PresetsController(Settings);
        Music = new MusicController(Settings, Paths.MusicDir) { PrewarmInBackground = true };
        Music.Prewarm();
        ChatSpeaker = new ChatSpeaker(Voices, ChatFilter, Speaker, Settings, Soundbites, Presets, Music);
        IntroStingers = new IntroStingersController(Settings);
        Commands = new ChatCommandHandler(ChatFilter, Voices, Soundbites)
        {
            OnSoundbitePlay = ChatSpeaker.EnqueueSoundbite,
        };
        Chat = new ChatCoordinator(Settings, ChatFilter, Twitch, ChatSpeaker, Speaker, IntroStingers, Commands);
    }

    /// <summary>Re-read every controller's state after a settings import
    /// and stop any music bed that was playing.</summary>
    public void ReloadAllFromSettings()
    {
        ChatFilter.ReloadFromSettings();
        Soundbites.ReloadFromSettings();
        IntroStingers.ReloadFromSettings();
        Presets.ReloadFromSettings();
        Music.ReloadFromSettings();
        MusicMixer.ClearMusic(force: true);
        Chat.ReloadFromSettings();
        Twitch.ReloadFromSettings();
        YouTube.ReloadFromSettings();
    }

    public AppPaths Paths { get; }
    public SettingsStore Settings { get; }
    public StatusHistory StatusHistory { get; }
    public VoiceController Voices { get; }

    /// <summary>The online Edge voices (also one of <see cref="Voices"/>' engines).</summary>
    public EdgeEngine Edge { get; }
    public WasapiAudioOutput Output { get; }
    public MusicMixer MusicMixer { get; }
    public SpeakWorker Speaker { get; }
    public DebouncedFolderWatcher Watcher { get; }
    public ChatFilterPipeline ChatFilter { get; }
    public TwitchChatController Twitch { get; }
    public YouTubeChatController YouTube { get; }
    public SoundbitesController Soundbites { get; }
    public PresetsController Presets { get; }
    public MusicController Music { get; }
    public ChatSpeaker ChatSpeaker { get; }
    public IntroStingersController IntroStingers { get; }
    public ChatCommandHandler Commands { get; }
    public ChatCoordinator Chat { get; }

    /// <summary>Route speech, soundbites and the music bed to one
    /// output device; null or empty selects the system default.</summary>
    public void SetOutputDevice(string? deviceId)
    {
        Output.DeviceId = deviceId;
        MusicMixer.SetDevice(deviceId);
    }

    public void Dispose()
    {
        Twitch.Dispose();
        YouTube.Dispose();
        Watcher.Dispose();
        Speaker.Dispose();
        MusicMixer.Dispose();
        foreach (var engine in Voices.Engines) engine.Dispose();
    }
}
