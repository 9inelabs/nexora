using System.Text.Json;
using Nexora.Audio.Dsp;
using Nexora.Audio.Mix;
using Nexora.Audio.Plugins;
using Nexora.Audio.Record;
using Nexora.Audio.Show;
using Nexora.Audio.X32;

namespace Nexora.Audio.Engine;

/// <summary>The desk's own settings (not part of a scene). Saved to audio/desk.json.</summary>
public sealed record DeskSettings
{
    public string? X32Host { get; init; }
    /// <summary>Keep the X32's own faders, mutes and sends matching NEX-Audio, ready for the failsafe.</summary>
    public bool ShadowMix { get; init; } = true;
    /// <summary>Moving a fader or mute on the X32 moves it in NEX-Audio too.</summary>
    public bool FollowDesk { get; init; }
    /// <summary>The Live Output PC: where the stream mix and the heartbeat go.</summary>
    public string? LiveOutputHost { get; init; }
    public bool Armed { get; init; }
    /// <summary>The X32 scene (0 to 99) that routes the room through NEX-Audio.</summary>
    public int DeskScene { get; init; }
    /// <summary>The X32 scene (0 to 99) where the X32 runs the room by itself.</summary>
    public int ConsoleScene { get; init; } = 1;
    public int TimeoutMs { get; init; } = 500;
    public bool HandedOver { get; init; }
    public int Epoch { get; init; }
    /// <summary>The scene last recalled or saved, shown on the screen.</summary>
    public string? CurrentSceneId { get; init; }
    /// <summary>The project (.nexa) last saved or opened: Save writes back to it.</summary>
    public string? ShowFile { get; init; }
    /// <summary>Projects opened or saved lately, newest first (at most 8).</summary>
    public List<string> RecentProjects { get; init; } = [];
    /// <summary>There were unsaved changes when the desk last ran (so a restart still says so).</summary>
    public bool ProjectUnsaved { get; init; }
    /// <summary>
    /// Preparing a show with no X32: the link to the X32, the failsafe, the heartbeat and the stream to the Live Output PC
    /// all pause, so nothing being tried reaches the room. The X32's address is kept for when it goes back online.
    /// </summary>
    public bool Offline { get; init; }
    /// <summary>The X32 as a control surface: its SELECT and SOLO buttons work NEX-Audio too (its faders follow with <see cref="FollowDesk"/>).</summary>
    public bool X32Surface { get; init; }
    /// <summary>The MIDI fader box (Mackie Control): the port it sends on, and the one it listens on. Null: none.</summary>
    public string? MidiIn { get; init; }
    public string? MidiOut { get; init; }
    /// <summary>The tablet and phone remote.</summary>
    public Remote.RemoteSettings Remote { get; init; } = new();
}

public sealed record X32SceneName(int Number, string Name);
public sealed record PluginSlotStatus(string RackId, string StripId, string Name, string Status, string? Message, int LatencySamples, bool HasEditor, int Misses);

/// <summary>Everything about the desk that the NEX-Audio screens show, besides the mix itself.</summary>
public sealed record DeskStatus(
    long Rev,
    DeskSettings Settings,
    bool X32Connected,
    string? X32Name,
    IReadOnlyList<X32SceneName> X32Scenes,
    int? X32CurrentScene,
    int ShadowPending,
    long StreamPackets,
    string? FailsafeNote,
    IReadOnlyList<SavedMixInfo> Scenes,
    IReadOnlyList<SavedMixInfo> Snapshots,
    IReadOnlyList<PluginInfo> Plugins,
    int PluginFiles,
    bool Scanning,
    string? ScanNote,
    IReadOnlyList<PluginSlotStatus> PluginSlots,
    double MixLatencyMs,
    double SceneFade)
{
    /// <summary>What Undo and Redo would do, or null.</summary>
    public string? UndoText { get; init; }
    public string? RedoText { get; init; }
    public IReadOnlyList<PresetInfo> Presets { get; init; } = [];
    /// <summary>The cue list and macros.</summary>
    public ShowState Show { get; init; } = new();
    public TapeStatus Tape { get; init; } = TapeStatus.Empty;
    public Studio.StudioStatus Studio { get; init; } = Nexora.Audio.Studio.StudioStatus.Empty;
    public IReadOnlyList<BackupInfo> Backups { get; init; } = [];
    public DateTime LastBackupUtc { get; init; }
    /// <summary>Seconds until the engine advances the cue list, or zero for manual GO.</summary>
    public double FollowRemaining { get; init; }
    /// <summary>A macro is running now.</summary>
    public string? RunningMacro { get; init; }
    /// <summary>Saved routing layouts (the factory layout last).</summary>
    public IReadOnlyList<RoutingInfo> Routings { get; init; } = [];
    /// <summary>Strips whose sound is late (plugins, look-ahead) or waits to line up with a slower path.</summary>
    public IReadOnlyList<StripLatency> Latency { get; init; } = [];
    /// <summary>The strip a control surface selected, and a number that goes up each time (the screen follows it).</summary>
    public string? SurfaceSelected { get; init; }
    public long SurfaceSelectSeq { get; init; }
    public IReadOnlyList<string> MidiInputs { get; init; } = [];
    public IReadOnlyList<string> MidiOutputs { get; init; } = [];
    /// <summary>The fader box, in words ("X-Touch: faders 1–8 are Ch 1–8").</summary>
    public string? MidiText { get; init; }
    public bool MidiConnected { get; init; }
    public bool RemoteRunning { get; init; }
    public string? RemoteError { get; init; }
    public IReadOnlyList<Remote.RemoteClient> RemoteClients { get; init; } = [];
    /// <summary>This PC's addresses on the church network, for typing into a phone.</summary>
    public IReadOnlyList<string> Addresses { get; init; } = [];
    /// <summary>The last thing a NEXORA trigger did.</summary>
    public string? TriggerNote { get; init; }
    /// <summary>Speech feed packets sent to NEXORA's Scripture PCs so far.</summary>
    public long SpeechPackets { get; init; }
    /// <summary>The newest events on the desk, newest first (the Diagnostics page).</summary>
    public IReadOnlyList<DeskEvent> Events { get; init; } = [];
    /// <summary>How many times the X32 link was lost since the desk started, and when the X32 last answered.</summary>
    public int X32Drops { get; init; }
    public DateTime? X32LastHeardUtc { get; init; }
    /// <summary>The drum library: every trigger sample, kit by kit.</summary>
    public IReadOnlyList<Drums.DrumSampleInfo> DrumSamples { get; init; } = [];
    /// <summary>The admin remote: laptops running the whole desk now, and whether the sound PC is listening for them.</summary>
    public IReadOnlyList<Remote.LaptopClient> Laptops { get; init; } = [];
    public bool LaptopsRunning { get; init; }
    public string? LaptopsError { get; init; }
    /// <summary>This sound PC's name on the network.</summary>
    public string PcName { get; init; } = "";
    /// <summary>Something changed since the project was last saved or opened.</summary>
    public bool ProjectUnsaved { get; init; }
    /// <summary>Recordings, plugins or drum samples the open project uses that are not on this PC.</summary>
    public IReadOnlyList<Show.MissingAsset> ProjectMissing { get; init; } = [];

    public static DeskStatus Empty { get; } = new(0, new DeskSettings(), false, null, [], null, 0, 0, null, [], [], [], 0, false, null, [], 0, 0);
}

/// <summary>Loudness of the stream mix, in LUFS and dB true peak.</summary>
public sealed record LoudnessReading(double Momentary, double ShortTerm, double Integrated, double TruePeak, double MaxTruePeak);

/// <summary>
/// NEX-Audio's desk: the mix, its scenes and snapshots, the link to the X32 (shadow mix, follow desk,
/// failsafe scenes), the stream to the Live Output PC, the heartbeat and the plugins.
/// It lives in the engine process, so it keeps going if every screen closes.
/// </summary>
public sealed partial class Desk : IDisposable, Remote.IRemoteDesk
{
    private readonly string _dir;
    private readonly string _mixFile, _settingsFile, _pluginsFile;
    private readonly Action<string> _log, _outer;
    private readonly object _gate = new();
    private readonly SceneStore _store;
    private readonly PresetStore _presets;
    private readonly MixHistory _history = new();
    private readonly X32Client _x32;
    private readonly HeartbeatSender? _heartbeat;
    private readonly StreamSender? _stream;
    private readonly SpeechSender? _speech;
    private readonly Timer _timer;
    private readonly IPluginHostLauncher _launcher;
    private readonly List<PluginProcessor> _plugins = [];
    private readonly string _id = Guid.NewGuid().ToString("n")[..8];
    private readonly Multitrack _tape;
    private readonly Studio.StudioPlayer _studio;
    private readonly string _showFile;
    private ShowState _show;
    private bool _backupDirty;
    /// <summary>Counts every change to anything a project holds; compared with the count when it was last saved.</summary>
    private long _editSeq, _savedSeq;
    private IReadOnlyList<Show.MissingAsset> _missing = [];

    /// <summary>Anything a project holds was changed (mix, scenes, presets, layouts, cue list).</summary>
    private void Edited() => Interlocked.Increment(ref _editSeq);
    private DateTime _lastBackup;
    private bool _backingUp;
    private volatile string? _runningMacro;

    private MixState _mix;
    private DeskSettings _settings;
    private MixEngine? _engine;
    private long _rev;
    private bool _mixDirty;
    private DateTime _mixChangedAt;
    private PluginList _pluginList;
    private bool _scanning;
    private string? _scanNote;
    private string? _failsafeNote;
    private long _hbSeq;
    private Func<(string State, bool Flowing)> _health = () => ("stopped", false);
    private DateTime _notFlowingSince = DateTime.MinValue;
    private int _shadowPending;
    private bool _syncBusy;
    private int _tick;
    private volatile bool _reloadPdc;
    private string? _lastTickError;
    private double _rate = 48000;
    private int _frames = 128;

    // A scene fading in.
    private MixState? _fadeFrom, _fadeTo;
    private DateTime _fadeStart;
    private double _fadeSeconds;

    public Desk(string dataDir, Action<string>? log = null, IPluginHostLauncher? launcher = null, bool network = true)
    {
        _dir = dataDir;
        Directory.CreateDirectory(dataDir);
        _mixFile = Path.Combine(dataDir, "mix.json");
        _settingsFile = Path.Combine(dataDir, "desk.json");
        _pluginsFile = Path.Combine(dataDir, "plugins.json");
        Events = new EventLog(Path.Combine(dataDir, "events"));
        var outer = log ?? (_ => { });
        _outer = outer;
        _log = t => { outer(t); Events.Add(t); };
        _store = new SceneStore(dataDir);
        _presets = new PresetStore(dataDir);
        _launcher = launcher ?? new ProcessHostLauncher(Environment.ProcessPath ?? "NexAudio.exe");
        _settings = LoadJson<DeskSettings>(_settingsFile) ?? new DeskSettings();
        _mix = (File.Exists(_mixFile) ? MixState.FromJson(File.ReadAllText(_mixFile)) : null) ?? MixState.CreateDefault();
        // Never start with the test signal playing into a bus.
        _mix.Tone.On = false;
        _pluginList = PluginScanner.Load(_pluginsFile);
        _showFile = Path.Combine(dataDir, "show.json");
        _show = LoadShow();
        _tape = new Multitrack(dataDir, _log);
        _tape.Changed += () => Changed?.Invoke();
        _studio = new Studio.StudioPlayer(_tape, dataDir, _log, StudioLooks, StudioPlugin);
        _studio.Changed += () => Changed?.Invoke();
        _studio.ReopenLast();
        _lastBackup = ShowFiles.Backups(dataDir).FirstOrDefault()?.SavedUtc ?? DateTime.MinValue;
        if (_settings.ProjectUnsaved) _editSeq = 1;
        if (File.Exists(_mixFile)) _ = Task.Run(() => BackupNow("start"));
        _x32 = new X32Client();
        _x32.ValueChanged += OnDeskValue;
        _x32.Changed += () => Changed?.Invoke();
        _x32.LinkChanged += OnX32Link;
        if (network)
        {
            _heartbeat = new HeartbeatSender(MakeHeartbeat) { Host = _settings.LiveOutputHost };
            _stream = new StreamSender(() => _engine?.StreamTap) { Host = StreamHost() };
            _speech = new SpeechSender(() => _engine is { SpeechOn: true } e ? e.SpeechTap : null);
        }
        _timer = new Timer(_ => Tick(), null, 100, 100);
        if (_settings.X32Host is { Length: > 0 } h && !_settings.Offline) _ = ConnectX32Async(h);
        if (_settings.Offline && _heartbeat != null) _heartbeat.Host = null;
        _network = network;
        StartSurfaces();
    }

    /// <summary>Something on the desk status changed (scenes, plugins, X32 link, failsafe).</summary>
    public event Action? Changed;
    /// <summary>A setting in the mix changed: the path and value (for the other screens).</summary>
    public event Action<string, JsonElement, long>? MixChanged;
    /// <summary>The whole mix changed shape (a bus or effect added, a scene recalled).</summary>
    public event Action<MixState, long>? MixReplaced;
    public event Action<string, bool>? Notice;

    public long Rev => Interlocked.Read(ref _rev);
    public DeskSettings Settings { get { lock (_gate) return _settings; } }
    public X32Client X32 => _x32;
    /// <summary>The desk's folder (audio).</summary>
    public string Dir => _dir;

    /// <summary>What happened on the desk: driver, dropouts, X32 link, failsafe, recalls (also kept in audio/events).</summary>
    public EventLog Events { get; }

    /// <summary>Writes to the log and the event log at a given level.</summary>
    public void Note(string text, EventLevel level)
    {
        _outer(text);
        Events.Add(text, level);
    }

    /// <summary>Loads the mix into the engine again from the desk's copy (after a fault inside the mix).</summary>
    public void ReloadMix() => _reloadPdc = true;

    private void OnX32Link(bool up)
    {
        if (Settings.Offline) return;
        if (up)
            Note("The X32 answers again. NEX-Audio sends it the whole mix again so the two agree.", EventLevel.Info);
        else
            Note("Lost the link to the X32 (network cable, switch or the X32 itself). The sound through USB is not affected; NEX-Audio keeps trying.", EventLevel.Problem);
    }

    /// <summary>A copy of the whole mix.</summary>
    public MixState Mix { get { lock (_gate) return _mix.Clone(); } }

    /// <summary>Tells the desk how the sound engine is doing (for the heartbeat and the failsafe).</summary>
    public void SetHealth(Func<(string State, bool Flowing)> health) => _health = health;

    // ---- The sound engine ----------------------------------------------------------------------

    /// <summary>Makes the mixing engine for a newly opened driver.</summary>
    public MixEngine Attach(int inputs, int outputs, int frames, double sampleRate)
    {
        DisposePlugins();
        _rate = sampleRate;
        _frames = frames;
        var engine = new MixEngine(inputs, outputs, frames, sampleRate, MakePlugin) { Drums = Drums };
        lock (_gate) engine.Load(_mix);
        _engine = engine;
        lock (_gate) _tape.Prepare(Math.Min(inputs, _mix.Channels.Count), sampleRate, frames);
        _studio.Prepare(outputs, sampleRate, frames);
        Changed?.Invoke();
        return engine;
    }

    public void Detach()
    {
        _tape.Detach();
        _studio.Detach();
        _engine = null;
        DisposePlugins();
        Changed?.Invoke();
    }

    public MixEngine? Engine => _engine;

    /// <summary>The multitrack recorder and virtual soundcheck player.</summary>
    public Multitrack Tape => _tape;
    /// <summary>Studio: the multitrack editor's player.</summary>
    public Studio.StudioPlayer Studio => _studio;

    private IReadOnlyList<Studio.ChannelLook> StudioLooks()
    {
        MixState m;
        lock (_gate) m = _mix;
        return m.Channels.Select((c, i) => new Studio.ChannelLook(i + 1, c.Colour, c.Icon)).ToList();
    }

    private Processor? MakePlugin(RackItem item)
    {
        if (item.Plugin is null) return null;
        try
        {
            var p = new PluginProcessor(item, _rate, _frames, _dir, _launcher, _log);
            p.LatencyChanged += () => _reloadPdc = true;
            p.StatusChanged += () => Changed?.Invoke();
            p.Edited += () => _mixDirty = true;
            lock (_plugins) _plugins.Add(p);
            return p;
        }
        catch (Exception ex)
        {
            Notice?.Invoke($"Could not start the plugin {item.Plugin.Name}: {ex.Message}", true);
            return null;
        }
    }

    /// <summary>A plug-in for Studio's own mixer: its own copy, apart from the desk's, so the live sound is never touched.</summary>
    private Processor? StudioPlugin(RackItem item, double rate, int frames)
    {
        if (item.Plugin is null) return null;
        try
        {
            return new PluginProcessor(item, rate, frames, _dir, _launcher, _log);
        }
        catch (Exception ex)
        {
            Notice?.Invoke($"Studio could not start the plugin {item.Plugin.Name}: {ex.Message}", true);
            return null;
        }
    }

    private void DisposePlugins()
    {
        List<PluginProcessor> list;
        lock (_plugins)
        {
            list = [.. _plugins];
            _plugins.Clear();
        }
        foreach (var p in list)
            try { p.Dispose(); } catch { }
    }

    // ---- Changing the mix ------------------------------------------------------------------------

    /// <summary>Changes one setting by its path (see <see cref="MixParams"/>).</summary>
    public bool Set(string path, JsonElement value)
    {
        long rev;
        var newStep = false;
        lock (_gate)
        {
            var level = MixHistory.IsLevel(path);
            var before = !level && _history.Wants(path) ? _mix.Clone() : null;
            if (!MixParams.Apply(_mix, path, value)) return false;
            if (before is not null && _history.Before(before, MixHistory.Describe(path), path)) newStep = true;
            else if (!level) _history.Touch(path);
            CancelFade();
            rev = Touch();
        }
        MixChanged?.Invoke(path, value, rev);
        if (newStep) Changed?.Invoke();
        return true;
    }

    /// <summary>Runs a change to the shape of the mix and sends everyone the new mix.</summary>
    public bool Change(Func<MixState, bool> change, string? label = null)
    {
        MixState copy;
        long rev;
        lock (_gate)
        {
            var before = _mix.Clone();
            if (!change(_mix)) return false;
            if (label is not null) _history.Before(before, label);
            _mix.Repair();
            CancelFade();
            rev = Touch();
            copy = _mix.Clone();
        }
        DropUnused();
        MixReplaced?.Invoke(copy, rev);
        if (label is not null) Changed?.Invoke();
        return true;
    }

    // ---- Undo, redo and presets --------------------------------------------------------------------

    public bool Undo() => Restore(_history.Undo);

    public bool Redo() => Restore(_history.Redo);

    private bool Restore(Func<MixState, MixState?> step)
    {
        MixState copy;
        long rev;
        lock (_gate)
        {
            var back = step(_mix);
            if (back is null) return false;
            back.Repair();
            CancelFade();
            _mix = back;
            rev = Touch();
            copy = _mix.Clone();
        }
        DropUnused();
        MixReplaced?.Invoke(copy, rev);
        Changed?.Invoke();
        return true;
    }

    public ChannelPreset SavePreset(string stripId, string name, string? folder = null)
    {
        Strip s;
        lock (_gate) s = (_mix.Find(stripId) ?? throw new InvalidOperationException("That strip could not be found.")).Clone();
        var p = _presets.Save(name, s, folder);
        Edited();
        Changed?.Invoke();
        return p;
    }

    public bool LoadPreset(string stripId, string presetId, string parts)
    {
        var p = _presets.Load(presetId);
        if (p is null) return false;
        if (p.InsertsOnly)
        {
            if (parts is not ("" or "all") && !parts.Split(',').Contains("fx")) return false;
            parts = "fx";
        }
        return Change(m => MixParams.Paste(m, stripId, p.Sound, parts), $"preset \"{p.Name}\" on {stripId}");
    }

    /// <summary>Moves one of your presets to another folder, or renames it.</summary>
    public bool MovePreset(string id, string? folder, string? name = null)
    {
        var ok = _presets.Move(id, folder, name);
        if (ok) Changed?.Invoke();
        return ok;
    }

    public bool DeletePreset(string id)
    {
        var ok = _presets.Delete(id);
        if (ok) Edited();
        if (ok) Changed?.Invoke();
        return ok;
    }

    private long Touch()
    {
        _engine?.Load(_mix);
        _mixDirty = true;
        _backupDirty = true;
        Edited();
        _mixChangedAt = DateTime.UtcNow;
        return Interlocked.Increment(ref _rev);
    }

    private void DropUnused()
    {
        var engine = _engine;
        if (engine is null) return;
        MixState m;
        lock (_gate) m = _mix;
        foreach (var p in engine.DropUnused(m).OfType<PluginProcessor>())
        {
            lock (_plugins) _plugins.Remove(p);
            // Let the audio thread finish its current buffer with it first.
            _ = Task.Delay(500).ContinueWith(_ => p.Dispose());
        }
    }

    /// <summary>Sets the strip the spectrum analyser listens to (null = the stream mix).</summary>
    public void Analyse(string? stripId)
    {
        if (_engine is not { } e) return;
        e.AnalyseId = stripId;
        lock (_gate) e.Load(_mix);
    }

    // ---- Scenes and snapshots ------------------------------------------------------------------

    public async Task<SavedMix> SaveAsync(string? id, string name, string notes, string by, bool snapshot, RecallScope scope, double fade, string[]? rackIds = null)
    {
        await CollectPluginStatesAsync();
        var mix = Mix;
        var previous = snapshot && id != null ? _store.Load(id,true) : null;
        if (previous?.RackIds != null) rackIds = previous.RackIds;
        if (rackIds != null)
        {
            scope &= RackSnapshot.Allowed;
            if (!snapshot || scope == RecallScope.None || rackIds.Length == 0 ||
                rackIds.Any(k => mix.Find(k)?.LiveInput == null ||
                    previous != null && !RackSnapshot.Matches(mix.Find(k),previous.Mix.Find(k))))
                throw new InvalidOperationException("Select existing racks and at least one recall section.");
        }
        var m = new SavedMix
        {
            Id = id ?? Guid.NewGuid().ToString("n")[..10], Name = name, Notes = notes, SavedBy = by, Scope = scope,
            FadeSeconds = Math.Clamp(fade, 0, 30), SavedUtc = DateTime.UtcNow, Mix = mix, RackIds = rackIds?.Distinct().ToArray(),
        };
        var saved = _store.Save(m, snapshot);
        Edited();
        if (!snapshot) SaveSettings(Settings with { CurrentSceneId = saved.Id });
        Changed?.Invoke();
        return saved;
    }

    public bool Recall(string id, bool snapshot, RecallScope? scope = null, double? fade = null, double tempo = 0)
    {
        var saved = _store.Load(id, snapshot);
        if (saved is null) return false;
        var sc = saved.Effective(scope);
        var seconds = fade ?? saved.FadeSeconds;
        MixState target, copy;
        long rev;
        lock (_gate)
        {
            if (saved.RackIds != null && (sc == RecallScope.None ||
                saved.RackIds.Any(k => !RackSnapshot.Matches(_mix.Find(k), saved.Mix.Find(k))))) return false;
            target = SceneRecall.Apply(_mix, saved.Mix, sc, saved.RackIds);
            if (tempo > 0) RackSnapshot.Tempo(target,tempo,saved.RackIds);
            _history.Before(_mix, $"recall \"{saved.Name}\"");
            if (seconds > 0.05)
            {
                _fadeFrom = _mix.Clone();
                _fadeTo = target;
                _fadeStart = DateTime.UtcNow;
                _fadeSeconds = seconds;
                // Everything except the levels jumps now; the levels glide from where they were.
                _mix = SceneRecall.Blend(_fadeFrom, _fadeTo, 0);
            }
            else
            {
                CancelFade();
                _mix = target;
            }
            rev = Touch();
            copy = _mix.Clone();
        }
        DropUnused();
        if (!snapshot) SaveSettings(Settings with { CurrentSceneId = id });
        MixReplaced?.Invoke(copy, rev);
        Changed?.Invoke();
        _log($"Recalled {(snapshot ? "snapshot" : "scene")} \"{saved.Name}\".");
        return true;
    }

    public bool Delete(string id, bool snapshot)
    {
        var ok = _store.Delete(id, snapshot);
        if (ok) Edited();
        Changed?.Invoke();
        return ok;
    }

    public void ReorderSnapshots(IReadOnlyList<string> ids)
    {
        _store.Reorder(ids);
        Changed?.Invoke();
    }

    /// <summary>Recalls the next (or previous) snapshot in the running order.</summary>
    public bool StepSnapshot(int direction, string? currentId)
    {
        var list = _store.Snapshots;
        if (list.Count == 0) return false;
        var i = currentId is null ? -1 : list.ToList().FindIndex(s => s.Id == currentId);
        var next = Math.Clamp(i + Math.Sign(direction), 0, list.Count - 1);
        if (i >= 0 && next == i) return false;
        return Recall(list[next].Id, true);
    }

    private void CancelFade()
    {
        _fadeFrom = _fadeTo = null;
    }

    private void FadeStep()
    {
        MixState copy;
        long rev;
        lock (_gate)
        {
            if (_fadeFrom is null || _fadeTo is null) return;
            var t = (DateTime.UtcNow - _fadeStart).TotalSeconds / _fadeSeconds;
            _mix = SceneRecall.Blend(_fadeFrom, _fadeTo, Math.Clamp(t, 0, 1));
            if (t >= 1) CancelFade();
            _engine?.Load(_mix);
            _mixDirty = true;
            rev = Interlocked.Increment(ref _rev);
            copy = _mix.Clone();
        }
        MixReplaced?.Invoke(copy, rev);
    }

    private async Task CollectPluginStatesAsync()
    {
        var engine = _engine;
        if (engine is null) return;
        List<(string strip, RackItem item)> items;
        lock (_gate) items = _mix.AllStrips().SelectMany(s => s.Rack.Where(r => r.Plugin != null).Select(r => (s.Id, r))).ToList();
        foreach (var (_, item) in items)
        {
            if (engine.ProcessorOf(item.Id) is not PluginProcessor p) continue;
            var (c, k) = await p.GetStateAsync(TimeSpan.FromSeconds(2));
            lock (_gate)
            {
                var live = _mix.AllStrips().SelectMany(s => s.Rack).FirstOrDefault(r => r.Id == item.Id);
                if (live?.Plugin != null) live.Plugin = live.Plugin with { State = c, ControllerState = k };
            }
        }
    }

    // ---- Plugins ---------------------------------------------------------------------------------

    public IReadOnlyList<PluginInfo> Plugins => _pluginList.Plugins;

    public void ScanPlugins()
    {
        if (_scanning) return;
        _scanning = true;
        _scanNote = "Looking for plugins…";
        Changed?.Invoke();
        _ = Task.Run(() =>
        {
            try
            {
                var exe = Environment.ProcessPath ?? "NexAudio.exe";
                var list = PluginScanner.Scan(_pluginList, exe, null, null, name =>
                {
                    _scanNote = $"Checking {name}…";
                    Changed?.Invoke();
                });
                _pluginList = list;
                PluginScanner.Save(_pluginsFile, list);
                _scanNote = list.Plugins.Count == 0
                    ? "No VST3 plugins were found. Install them into C:\\Program Files\\Common Files\\VST3."
                    : $"Found {list.Plugins.Count} plugins" + (list.Failed.Count > 0 ? $" ({list.Failed.Count} files could not be opened)." : ".");
            }
            catch (Exception ex)
            {
                _scanNote = "Could not look for plugins: " + ex.Message;
            }
            _scanning = false;
            Changed?.Invoke();
        });
    }

    private PluginProcessor? Slot(string rackId) => _engine?.ProcessorOf(rackId) as PluginProcessor;

    public void ShowPluginEditor(string rackId)
    {
        var p = Slot(rackId) ?? throw new InvalidOperationException("That plugin is not running. Start the sound engine first.");
        p.ShowEditor(p.Name);
    }

    public void RetryPlugin(string rackId) => Slot(rackId)?.Retry();

    // ---- X32 link ---------------------------------------------------------------------------------

    public async Task<bool> ConnectX32Async(string host)
    {
        SaveSettings(Settings with { X32Host = host });
        if (Settings.Offline)
        {
            Notice?.Invoke("NEX-Audio is offline (preparing a show). Go back online to link to the X32.", true);
            return false;
        }
        var info = await _x32.ConnectAsync(host);
        if (info is null)
        {
            Notice?.Invoke($"No X32 answered at {host}. Check the address on the X32's Setup > Network page.", true);
            return false;
        }
        await _x32.RequestScenesAsync();
        // Ask for the desk's current values, so the shadow mix only sends what differs.
        // (Those answers are only remembered: they never move NEX-Audio's own mix, even with Follow the desk on.)
        foreach (var addr in ShadowMix.Desired(Mix).Keys) await _x32.SendAsync(new OscMessage(addr));
        // Every preamp too, so the first turn of a gain knob on the X32 is heard as a change.
        for (var h = 0; h < 32; h++) await _x32.SendAsync(new OscMessage($"/headamp/{h:000}/gain"));
        Changed?.Invoke();
        return true;
    }

    public void DisconnectX32()
    {
        SaveSettings(Settings with { X32Host = null });
        _x32.Disconnect();
    }

    private void OnDeskValue(string address, float value)
    {
        var settings = Settings;
        // The engineer's hand is on this control: do not send it back for a moment.
        _x32Touch.Moved(address);
        if (settings.X32Surface && address.StartsWith("/-stat/", StringComparison.Ordinal))
        {
            SurfacePress? press;
            lock (_gate) press = X32Surface.FromDesk(_mix, address, value);
            if (press is not { } p) return;
            if (p.Solo is { } solo) Set($"{p.StripId}.solo", JsonSerializer.SerializeToElement(solo));
            else Select(p.StripId, fromSurface: true);
            return;
        }
        if (!settings.FollowDesk && !settings.X32Surface) return;
        (string Path, object Value)? change;
        lock (_gate) change = ShadowMix.FromDesk(_mix, address, value);
        if (change is not { } c) return;
        var el = JsonSerializer.SerializeToElement(c.Value, c.Value.GetType());
        Set(c.Path, el);
    }

    /// <summary>
    /// Goes offline to prepare a show with no X32 (the link, failsafe, heartbeat and stream pause), or back online
    /// (the X32 links again and its mix is brought into step with NEX-Audio).
    /// </summary>
    public async Task SetOfflineAsync(bool offline)
    {
        var s = Settings;
        if (s.Offline == offline) return;
        SaveSettings(s with { Offline = offline });
        if (offline)
        {
            _x32.Disconnect();
            _failsafeNote = null;
            _notFlowingSince = DateTime.MinValue;
            _log("Desk offline: preparing a show without the X32.");
        }
        else
        {
            _log("Desk back online.");
            if (s.X32Host is { Length: > 0 } h) await ConnectX32Async(h);
        }
        if (_heartbeat != null) _heartbeat.Host = offline ? null : s.LiveOutputHost;
        if (_stream != null) _stream.Host = StreamHost();
        ApplySurfaces();
        Changed?.Invoke();
    }

    // ---- Failsafe ---------------------------------------------------------------------------------

    public void Configure(Func<DeskSettings, DeskSettings> change)
    {
        var s = change(Settings);
        s = s with
        {
            DeskScene = Math.Clamp(s.DeskScene, 0, 99), ConsoleScene = Math.Clamp(s.ConsoleScene, 0, 99),
            TimeoutMs = Math.Clamp(s.TimeoutMs, 200, 5000),
        };
        SaveSettings(s);
        if (_heartbeat != null) _heartbeat.Host = s.Offline ? null : s.LiveOutputHost;
        if (_stream != null) _stream.Host = StreamHost();
        Changed?.Invoke();
    }

    private string? StreamHost()
    {
        var s = Settings;
        bool send;
        lock (_gate) send = _mix.StreamSettings.SendToLiveOutput;
        return send && !s.Offline ? s.LiveOutputHost : null;
    }

    /// <summary>What NEXORA's Scripture PC sees for the speech feed ("SOUND-PC · Pastor"), or null when it is off.</summary>
    private string? SpeechLabel()
    {
        if (Settings.Offline) return null;
        string id;
        string name;
        lock (_gate)
        {
            id = _mix.Speech.Channel;
            if (id.Length == 0) return null;
            name = _mix.Find(id)?.Name ?? "";
        }
        if (string.IsNullOrWhiteSpace(name)) name = "Ch " + id[2..];
        return $"{Environment.MachineName} · {name.Trim()}";
    }

    private long SpeechPackets => _speech?.PacketsSent ?? 0;

    /// <summary>Hands the room to the X32 now (the "Console only" scene).</summary>
    public async Task HandOverAsync(string reason)
    {
        var s = Settings;
        SaveSettings(s with { HandedOver = true });
        _failsafeNote = $"{reason} The X32 runs the room on scene {s.ConsoleScene + 1}.";
        Note("Failsafe: " + _failsafeNote, EventLevel.Problem);
        if (_x32.Connected) await _x32.RecallSceneAsync(s.ConsoleScene);
        else if (s.X32Host is { } h) await X32Client.RecallSceneAsync(h, s.ConsoleScene);
        Changed?.Invoke();
    }

    /// <summary>Brings the room back to NEX-Audio (the "NEX-Audio desk" scene), at a quiet moment.</summary>
    public async Task<bool> ReturnAsync()
    {
        var (state, flowing) = _health();
        if (state != "running" || !flowing)
        {
            Notice?.Invoke("NEX-Audio's sound is not running yet, so the room stays on the X32.", true);
            return false;
        }
        var s = Settings;
        if (!_x32.Connected)
        {
            Notice?.Invoke("Connect to the X32 first (X32 link).", true);
            return false;
        }
        await ShadowMix.SyncAsync(_x32, Mix, 2000);
        await _x32.RecallSceneAsync(s.DeskScene);
        SaveSettings(s with { HandedOver = false, Epoch = s.Epoch + 1 });
        _failsafeNote = null;
        _notFlowingSince = DateTime.MinValue;
        Note("Room returned to NEX-Audio.", EventLevel.Warning);
        Changed?.Invoke();
        return true;
    }

    private Heartbeat MakeHeartbeat()
    {
        var s = Settings;
        var (state, flowing) = _health();
        return new Heartbeat(_id, Environment.MachineName, Interlocked.Increment(ref _hbSeq), state, flowing, s.Armed, s.HandedOver, s.Epoch,
            s.X32Host, s.DeskScene, s.ConsoleScene, s.TimeoutMs);
    }

    // ---- Housekeeping ---------------------------------------------------------------------------

    private void Tick()
    {
        try
        {
            _tick++;
            // Remember across a restart whether there are unsaved changes (written only when that flips).
            var unsaved = Interlocked.Read(ref _editSeq) != Interlocked.Read(ref _savedSeq);
            if (unsaved != _settings.ProjectUnsaved) SaveSettings(Settings with { ProjectUnsaved = unsaved });
            FadeStep();
            FollowStep();
            DrumTick();
            if (_speech is not null && _tick % 5 == 0) _speech.Label = SpeechLabel();

            if (_reloadPdc)
            {
                _reloadPdc = false;
                lock (_gate) _engine?.Load(_mix);
                Changed?.Invoke();
            }
            List<PluginProcessor> plugs;
            lock (_plugins) plugs = [.. _plugins];
            foreach (var p in plugs) p.Service();

            // The engine itself also hands over if its own sound stops while armed (the Live Output PC may be off).
            var s = Settings;
            var (state, flowing) = _health();
            if (s.Armed && !s.HandedOver && !s.Offline && _engine != null)
            {
                if (flowing) _notFlowingSince = DateTime.MinValue;
                else if (_notFlowingSince == DateTime.MinValue) _notFlowingSince = DateTime.UtcNow;
                else if ((DateTime.UtcNow - _notFlowingSince).TotalMilliseconds > s.TimeoutMs)
                    _ = HandOverAsync("NEX-Audio's sound stopped.");
            }

            // Keep the X32's own mix in step, a few times a second.
            if ((s.ShadowMix || s.X32Surface) && !s.Offline && _x32.Connected && !_syncBusy && _tick % 2 == 0)
            {
                _syncBusy = true;
                var m = Mix;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        _shadowPending = await ShadowMix.SyncAsync(_x32, m, 200, a => _x32Touch.Held(a));
                        if (s.X32Surface) await X32Surface.SyncAsync(_x32, m, a => _x32Touch.Held(a));
                    }
                    catch { }
                    finally { _syncBusy = false; }
                });
            }

            if (_stream != null) _stream.Host = StreamHost();

            // Levels for the remote and the fader box.
            if (_engine is { } live) _peaks = live.TakeRemotePeaks();
            SurfaceTick();

            // The recorder's clock, twice a second.
            if ((_tape.Recording || _tape.Rolling) && _tick % 5 == 0) Changed?.Invoke();
            // Studio's clock, and stopping at the end of a session.
            if (_tick % 2 == 0) _studio.Tick();

            // A backup of the whole desk every ten minutes while it is being changed.
            if (_backupDirty && !_backingUp && DateTime.UtcNow - _lastBackup > TimeSpan.FromMinutes(10))
                _ = Task.Run(() => BackupNow("auto"));

            // Save the mix a moment after it stops changing.
            if (_mixDirty && DateTime.UtcNow - _mixChangedAt > TimeSpan.FromSeconds(1)) SaveMix();
        }
        catch (Exception ex)
        {
            if (ex.Message != _lastTickError) Note("Desk tick: " + ex.Message, EventLevel.Warning);
            _lastTickError = ex.Message;
        }
    }

    public DeskStatus Status
    {
        get
        {
            var s = Settings;
            var engine = _engine;
            List<PluginSlotStatus> slots = [];
            if (engine != null)
            {
                MixState m;
                lock (_gate) m = _mix;
                foreach (var st in m.AllStrips())
                    foreach (var r in st.Rack.Where(r => r.Type == "plugin"))
                        if (engine.ProcessorOf(r.Id) is PluginProcessor p)
                            slots.Add(new PluginSlotStatus(r.Id, st.Id, p.Name, p.Status, p.Message, p.Latency, p.HasEditor, p.Misses));
            }
            return new DeskStatus(
                Rev, s, _x32.Connected, _x32.Info?.Name,
                _x32.Scenes.OrderBy(k => k.Key).Select(k => new X32SceneName(k.Key, k.Value)).ToList(), _x32.CurrentScene,
                _shadowPending, _stream?.PacketsSent ?? 0, _failsafeNote,
                _store.Scenes, _store.Snapshots, _pluginList.Plugins, _pluginList.Seen.Count, _scanning, _scanNote, slots,
                engine is null ? 0 : engine.MixLatency * 1000.0 / engine.SampleRate,
                _fadeTo != null ? Math.Clamp((DateTime.UtcNow - _fadeStart).TotalSeconds / _fadeSeconds, 0, 1) : 0)
            {
                UndoText = _history.UndoLabel, RedoText = _history.RedoLabel, Presets = _presets.List(),
                Show = ShowCopy, FollowRemaining = FollowRemaining, Tape = _tape.Status, Studio = _studio.Status, Backups = ShowFiles.Backups(_dir), LastBackupUtc = _lastBackup, RunningMacro = _runningMacro,
                Routings = Routings.List(), Latency = LatencyList(),
                SurfaceSelected = _selected, SurfaceSelectSeq = Interlocked.Read(ref _selectSeq),
                MidiInputs = _midiInputs, MidiOutputs = _midiOutputs, MidiText = MidiText(), MidiConnected = _midiInPort is not null,
                RemoteRunning = _remote?.Running ?? false, RemoteError = _remoteError, RemoteClients = _remote?.Clients ?? [],
                Addresses = LanAddresses(), TriggerNote = _triggerNote, SpeechPackets = SpeechPackets,
                Events = Events.Latest(80), X32Drops = _x32.Drops, DrumSamples = DrumSamples,
                Laptops = _laptops, LaptopsRunning = _laptopsRunning, LaptopsError = _laptopsError, PcName = Environment.MachineName,
                X32LastHeardUtc = _x32.LastHeard == DateTime.MinValue ? null : _x32.LastHeard,
                ProjectUnsaved = Interlocked.Read(ref _editSeq) != Interlocked.Read(ref _savedSeq), ProjectMissing = _missing,
            };
        }
    }

    public LoudnessReading? Loudness()
    {
        var e = _engine;
        if (e is null) return null;
        e.Loudness.Update();
        var l = e.Loudness;
        return new LoudnessReading(l.Momentary, l.ShortTerm, l.Integrated, l.TruePeakDb, l.MaxTruePeakDb);
    }

    public void ResetLoudness() => _engine?.Loudness.ResetIntegrated();

    // ---- Files -------------------------------------------------------------------------------------

    private readonly object _saveGate = new();

    /// <summary>
    /// Writes the mix to disk. One save at a time, each taking the mix as it is when its turn comes, so a slower
    /// save from the timer can never land after (and over) a newer one, for example the last save on closing.
    /// </summary>
    private void SaveMix()
    {
        lock (_saveGate)
        {
            string json;
            lock (_gate)
            {
                _mixDirty = false;
                json = JsonSerializer.Serialize(_mix, MixState.Json);
            }
            // On Windows a virus scanner or a backup reading the file can hold it for a moment: try again a few times.
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    var tmp = _mixFile + ".tmp";
                    File.WriteAllText(tmp, json);
                    File.Move(tmp, _mixFile, true);
                    break;
                }
                catch (Exception ex) when (attempt < 20 && ex is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(25);
                }
                catch (Exception ex)
                {
                    _log("Could not save the mix: " + ex.Message);
                    break;
                }
            }
        }
    }

    /// <summary>Brings a Phase 1 patch (output = input number, off or tone) into the mix's outputs, the first time.</summary>
    public void ImportPatch(int[]? patch)
    {
        if (patch is null || File.Exists(_mixFile)) return;
        Change(m =>
        {
            for (var o = 0; o < m.Outputs.Count && o < patch.Length; o++)
                m.Outputs[o].Source = patch[o] switch { EngineCore.Tone => "tone", >= 0 and var i => $"in:{i + 1}", _ => "off" };
            return true;
        });
        SaveMix();
    }

    private void SaveSettings(DeskSettings s)
    {
        lock (_gate)
        {
            _settings = s;
            try
            {
                var tmp = _settingsFile + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(s, MixState.Json));
                File.Move(tmp, _settingsFile, true);
            }
            catch (Exception ex) { _log("Could not save desk settings: " + ex.Message); }
        }
    }

    private static T? LoadJson<T>(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file), MixState.Json) : default; }
        catch { return default; }
    }

    public void Dispose()
    {
        // Wait for a timer tick that is already running (it may be saving the mix), then save the latest.
        using (var done = new ManualResetEvent(false))
            if (_timer.Dispose(done)) done.WaitOne(2000);
        _tape.Dispose();
        SaveMix();
        _heartbeat?.Dispose();
        _stream?.Dispose();
        _speech?.Dispose();
        _x32.Dispose();
        DisposeSurfaces();
        DisposePlugins();
    }
}
