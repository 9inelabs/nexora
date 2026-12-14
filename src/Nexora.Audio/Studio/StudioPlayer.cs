using Nexora.Audio.Dsp;
using Nexora.Audio.Mix;
using Nexora.Audio.Record;

namespace Nexora.Audio.Studio;

public enum StudioState
{
    /// <summary>No session open.</summary>
    Closed,
    Stopped,
    Playing,
}

/// <summary>What the Studio screen shows about the session that is open.</summary>
public sealed record StudioStatus(
    StudioState State,
    string? TakeId,
    string? Name,
    /// <summary>The recording's folder: the screen reads studio.json and the waveform overviews from it.</summary>
    string? Dir,
    long Rev,
    double Position,
    double Length,
    /// <summary>The first of the two outputs Studio plays on (from 0), or -1 when none is picked.</summary>
    int OutputLeft,
    long Underruns,
    string? Note,
    double SampleRate,
    /// <summary>What Undo would take back ("Cut", "Move 3 clips"…), or null when there is nothing to undo.</summary>
    string? UndoLabel = null,
    string? RedoLabel = null,
    /// <summary>True when Studio plays through its own mix (a copy of the desk), false for the plain mix.</summary>
    bool HasMix = false,
    /// <summary>Each track's level while playing (0 to 1, in the session's track order), for the mixer's meters.</summary>
    float[]? Levels = null,
    /// <summary>Studio is recording takes (not the desk's own recording).</summary>
    bool Recording = false,
    /// <summary>While Studio records: the channels being recorded.</summary>
    int[]? RecordingInputs = null,
    /// <summary>While Studio records with a loop: which time round it is on (from 1).</summary>
    int Pass = 0,
    /// <summary>A bounce going on: how far (0 to 1), or -1 when none.</summary>
    double Bounce = -1,
    /// <summary>The folder the last bounce wrote to, and the files, for the screen to show.</summary>
    string? BounceFolder = null,
    string[]? BounceFiles = null)
{
    public static StudioStatus Empty { get; } = new(StudioState.Closed, null, null, null, 0, 0, 0, -1, 0, null, 0);
}

/// <summary>
/// Studio's player in the engine. It plays the open session to a pair of outputs (headphones or the control-room
/// speakers), rendered on its own thread from the recorded files, so the desk's sound thread only ever copies a
/// ready-made block. While the desk is recording, Studio does not play: the service always comes first.
/// </summary>
public sealed class StudioPlayer : IDisposable
{
    private const int BlockFrames = 1024;
    private readonly Multitrack _tape;
    private readonly Action<string> _log;
    private readonly Func<IReadOnlyList<ChannelLook>> _looks;
    private readonly string _settingsFile;
    private readonly object _gate = new();

    private string? _dir;
    private Take? _take;
    private StudioSession? _session;
    private volatile Voice? _voice;
    private long _position;
    private int _outLeft = -1;
    private int _outputs;
    private double _rate;
    private int _maxFrames;
    private volatile bool _ready;
    private string? _note;

    public StudioPlayer(Multitrack tape, string dataDir, Action<string>? log = null, Func<IReadOnlyList<ChannelLook>>? looks = null,
        Func<RackItem, double, int, Processor?>? plugins = null)
    {
        _plugins = plugins;
        _tape = tape;
        _log = log ?? (_ => { });
        _looks = looks ?? (() => []);
        _settingsFile = Path.Combine(dataDir, "studio.txt");
        _lastFile = Path.Combine(dataDir, "studio-last.txt");
        try
        {
            if (File.Exists(_settingsFile) && int.TryParse(File.ReadAllText(_settingsFile).Trim(), out var l)) _outLeft = l;
        }
        catch (Exception) { }
    }

    private readonly string _lastFile;

    // ---- Studio's own mix ----------------------------------------------------------------------

    private readonly Func<RackItem, double, int, Processor?>? _plugins;
    private readonly List<Processor> _made = [];
    private MixEngine? _mix;
    private string? _mixLoaded;

    /// <summary>The mixer Studio plays through, kept while the recording is open so effects keep their state between plays.</summary>
    public MixEngine? MixEngine => _mix;

    /// <summary>Brings Studio's mixer up to date with the session (made, changed, or dropped for the plain mix).</summary>
    private void SyncMix(StudioSession? s)
    {
        if (s?.Mix is not { Length: > 0 } json)
        {
            if (_mix is not null)
            {
                // Stop first, so no effect is closed while the sound is still running through it.
                Stop();
                DropMix();
            }
            return;
        }
        var rate = s.SampleRate > 0 ? s.SampleRate : _rate > 0 ? _rate : 48000;
        if (_mix is null || Math.Abs(_mix.SampleRate - rate) > 1)
        {
            DropMix();
            _mix = new MixEngine(Math.Max(MixState.ChannelCount, s.Tracks.Select(t => t.Input).DefaultIfEmpty(0).Max()), MixState.OutputCount, BlockFrames, rate,
                item =>
                {
                    var p = _plugins?.Invoke(item, rate, BlockFrames);
                    if (p is not null) lock (_made) _made.Add(p);
                    return p;
                });
        }
        if (_mixLoaded == json) return;
        if (MixState.FromJson(json) is { } m)
        {
            _mix.Load(m);
            foreach (var gone in _mix.DropUnused(m))
            {
                lock (_made) _made.Remove(gone);
                (gone as IDisposable)?.Dispose();
            }
        }
        _mixLoaded = json;
    }

    private void DropMix()
    {
        if (_voice is { } v) v.Renderer.Mix = null;
        _mix = null;
        _mixLoaded = null;
        List<Processor> list;
        lock (_made)
        {
            list = [.. _made];
            _made.Clear();
        }
        foreach (var p in list) (p as IDisposable)?.Dispose();
    }

    /// <summary>Opens again whatever was open when NEX-Audio (or the PC) last stopped, if it is still there.</summary>
    public void ReopenLast()
    {
        try
        {
            if (!File.Exists(_lastFile)) return;
            var id = File.ReadAllText(_lastFile).Trim();
            if (id.Length > 0 && _tape.Find(id) is not null) Open(id);
        }
        catch (Exception ex) { _log("Studio could not open the last recording again: " + ex.Message); }
    }

    /// <summary>Something the Studio screen shows changed.</summary>
    public event Action? Changed;

    public bool Playing => _voice is not null;
    /// <summary>Studio is recording takes.</summary>
    public bool IsRecording => _voice?.Rec is not null;
    public StudioSession? Session { get { lock (_gate) return _session; } }

    // ---- The sound engine ----------------------------------------------------------------------

    public void Prepare(int outputs, double sampleRate, int maxFrames)
    {
        _outputs = outputs;
        _rate = sampleRate;
        _maxFrames = maxFrames;
        _ready = true;
        Changed?.Invoke();
    }

    public void Detach()
    {
        _ready = false;
        Stop();
    }

    /// <summary>
    /// Sound thread, after the desk's mix: Studio's two outputs play the session instead of what the desk sent there.
    /// While Studio records, the inputs of each block it played are recorded, so the takes line up with what was heard.
    /// </summary>
    public void Process(float[][] ins, float[][] outs, int frames)
    {
        var v = _voice;
        if (v is null) return;
        var l = v.OutLeft;
        if (l < 0 || l + 1 >= outs.Length) return;
        var dl = outs[l];
        var dr = outs[l + 1];
        if (dl.Length < frames || dr.Length < frames) return;
        if (v.Ring.Count >= frames * 2)
        {
            if (v.Rec is { } rec)
            {
                if (rec.Start < 0) rec.Start = v.Start + Interlocked.Read(ref v.Played);
                rec.Session.Capture(i => i < ins.Length ? ins[i] : null, frames);
                rec.Session.EndBlock(frames);
            }
            v.Ring.Read(v.Scratch, 0, frames * 2);
            for (var n = 0; n < frames; n++)
            {
                dl[n] = v.Scratch[n * 2];
                dr[n] = v.Scratch[n * 2 + 1];
            }
            Interlocked.Add(ref v.Played, frames);
        }
        else
        {
            Array.Clear(dl, 0, frames);
            Array.Clear(dr, 0, frames);
            if (v.Ended)
            {
                // The last few frames of the session, then silence.
                var left = v.Ring.Read(v.Scratch, 0, v.Ring.Count) / 2;
                for (var n = 0; n < left; n++)
                {
                    dl[n] = v.Scratch[n * 2];
                    dr[n] = v.Scratch[n * 2 + 1];
                }
                Interlocked.Add(ref v.Played, left);
            }
            // Before the end, the disk fell behind for a moment.
            else if (v.Primed) Interlocked.Increment(ref v.Underruns);
        }
    }

    // ---- Sessions ----------------------------------------------------------------------------------

    /// <summary>Opens a recording in Studio, laying it out on the timeline the first time.</summary>
    public void Open(string takeId)
    {
        if (_tape.Current is { } cur && cur.Take.Id == takeId) throw new InvalidOperationException("That recording is still going. Stop recording first.");
        var (dir, take) = _tape.Find(takeId) ?? throw new InvalidOperationException("That recording could not be found.");
        if (take.Open) throw new InvalidOperationException("That recording was cut short. Mend it first (the Mend button), then open it.");
        var session = StudioSession.Load(dir);
        if (session is null || session.TakeId != take.Id)
        {
            session = StudioSession.FromTake(take, dir, _looks());
            try { session.Save(dir); }
            catch (Exception ex) { throw new InvalidOperationException("Studio could not save its layout beside the recording: " + ex.Message); }
        }
        Stop();
        DropMix();
        lock (_gate)
        {
            _dir = dir;
            _take = take;
            _session = session;
            _undo.Clear();
            _redo.Clear();
            _mergeKey = null;
            Interlocked.Exchange(ref _position, 0);
            _note = null;
        }
        try { File.WriteAllText(_lastFile, take.Id); }
        catch (Exception) { }
        _log($"Studio opened \"{take.Name}\".");
        Changed?.Invoke();
    }

    public void Close()
    {
        Stop();
        lock (_gate)
        {
            _dir = null;
            _take = null;
            _session = null;
            Interlocked.Exchange(ref _position, 0);
        }
        DropMix();
        try { File.Delete(_lastFile); }
        catch (Exception) { }
        Changed?.Invoke();
    }

    /// <summary>The two outputs Studio plays on: the first of the pair (from 0), or -1 for none.</summary>
    public void SetOutput(int left)
    {
        if (left < -1 || (_outputs > 0 && left + 1 >= _outputs)) throw new InvalidOperationException("Pick a pair of outputs the sound card has.");
        _outLeft = left;
        try { File.WriteAllText(_settingsFile, left.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        catch (Exception) { }
        var v = _voice;
        if (v is not null) v.OutLeft = left;
        Changed?.Invoke();
    }

    public void Play()
    {
        StudioSession s;
        string dir;
        Take take;
        lock (_gate)
        {
            if (_session is null || _dir is null || _take is null) throw new InvalidOperationException("Open a recording in Studio first.");
            s = _session;
            dir = _dir;
            take = _take;
        }
        if (_tape.Recording) throw new InvalidOperationException("The desk is recording. Studio plays again when the recording stops.");
        if (!_ready) throw new InvalidOperationException("Start the sound first (Setup > Driver), then play.");
        if (_outLeft < 0) throw new InvalidOperationException("Pick where Studio plays (Plays on), for example your headphones.");
        if (s.SampleRate > 0 && Math.Abs(s.SampleRate - _rate) > 1)
            throw new InvalidOperationException($"This recording is at {s.SampleRate / 1000.0:0.#} kHz but the sound card runs at {_rate / 1000:0.#} kHz. Set the sound card to {s.SampleRate / 1000.0:0.#} kHz to play it.");
        if (_voice is not null) return;
        var len = s.Length;
        var from = Interlocked.Read(ref _position);
        if (from >= len) from = 0;
        Start(dir, take, s, from);
        Changed?.Invoke();
    }

    private void Start(string dir, Take take, StudioSession s, long from, long loopFrom = -1, long loopTo = -1, VoiceRec? rec = null)
    {
        SyncMix(s);
        var v = new Voice(new StudioRenderer(dir, take, s) { Mix = _mix }, from, Math.Max(BlockFrames * 8, _maxFrames * 6), _maxFrames, _outLeft,
            rec is not null ? long.MaxValue : s.Length, _log, loopFrom, loopTo) { Rec = rec };
        Interlocked.Exchange(ref _position, from);
        var old = _voice;
        _voice = v;
        old?.Dispose();
    }

    // ---- Recording takes in Studio -----------------------------------------------------------------

    /// <summary>The sound card's round trip in frames (input plus output latency), to line takes up with what was heard.</summary>
    public int Latency { get; set; }

    /// <summary>Two seconds of run-up before a punch or loop, to come in on time.</summary>
    public const double RunUpSeconds = 2;

    /// <summary>
    /// Records takes: plays the session from <paramref name="from"/> (or a run-up before the punch or loop) so the
    /// musicians hear it, and records the given channels' inputs. With a loop, it goes round and round, a take each
    /// time; with a punch stretch, only that stretch is kept. Stop keeps the takes.
    /// </summary>
    public void Record(IReadOnlyList<int> inputs, long from, Func<int, string> channelName, RecordFormat format,
        long punchIn = -1, long punchOut = -1, long loopFrom = -1, long loopTo = -1)
    {
        StudioSession s;
        string dir;
        Take take;
        lock (_gate)
        {
            if (_session is null || _dir is null || _take is null) throw new InvalidOperationException("Open a recording in Studio first.");
            s = _session;
            dir = _dir;
            take = _take;
        }
        if (_tape.Recording) throw new InvalidOperationException("The desk is recording. Studio records takes when the desk's recording stops.");
        if (!_ready) throw new InvalidOperationException("Start the sound first (Setup > Driver), then record.");
        if (_outLeft < 0) throw new InvalidOperationException("Pick where Studio plays (Plays on), so the musicians hear the session while they record.");
        if (s.SampleRate > 0 && Math.Abs(s.SampleRate - _rate) > 1)
            throw new InvalidOperationException($"This recording is at {s.SampleRate / 1000.0:0.#} kHz but the sound card runs at {_rate / 1000:0.#} kHz. Set the sound card to {s.SampleRate / 1000.0:0.#} kHz to record into it.");
        var list = inputs.Where(n => n >= 1 && n <= _tape.Inputs).Distinct().Order().ToList();
        if (list.Count == 0) throw new InvalidOperationException("Pick the track (or tracks) to record onto. The main mix cannot be recorded in Studio.");
        var loops = loopFrom >= 0 && loopTo - loopFrom >= (long)(_rate * 0.5);
        var punches = !loops && punchIn >= 0 && punchOut - punchIn >= StudioOps.MinLength;
        if (loopFrom >= 0 && !loops) throw new InvalidOperationException("Pick a stretch of at least half a second to loop.");
        var runUp = (long)(_rate * RunUpSeconds);
        if (loops) from = Math.Max(0, loopFrom - runUp);
        else if (punches) from = Math.Max(0, Math.Min(from, punchIn - runUp));
        Stop();

        var root = Path.Combine(dir, TakesFolder);
        Directory.CreateDirectory(root);
        var n = 1;
        while (Directory.Exists(Path.Combine(root, $"{n:00}"))) n++;
        var folder = Path.Combine(TakesFolder, $"{n:00}");
        var recDir = Path.Combine(dir, folder);
        Directory.CreateDirectory(recDir);
        var recTake = new Take { Id = $"{take.Id}-studio-{n:00}", Name = $"{take.Name} · Studio {n}", SampleRate = (int)_rate, Format = format, StartedUtc = DateTime.UtcNow };
        foreach (var i in list)
            recTake.Tracks.Add(new TakeTrack { Input = i, Name = channelName(i), File = $"{i:00} {Multitrack.SafeName(channelName(i))}.wav" });
        var session = new Multitrack.RecSession(recDir, recTake, (int)_rate, Math.Max(_maxFrames, 64), format, false, _log);
        var rec = new VoiceRec(session, folder, [.. list], loops ? loopFrom : -1, loops ? loopTo : -1, punches ? punchIn : -1, punches ? punchOut : -1, Latency);
        Start(dir, take, s, from, loops ? loopFrom : -1, loops ? loopTo : -1, rec);
        _note = null;
        _log($"Studio is recording {list.Count} channel{(list.Count == 1 ? "" : "s")} into \"{take.Name}\"{(loops ? " round a loop" : punches ? " (punch)" : "")}.");
        Changed?.Invoke();
    }

    // ---- Bounce -----------------------------------------------------------------------------------

    private CancellationTokenSource? _bounce;
    private volatile float _bounceProgress;
    private string? _bounceFolder;
    private string[]? _bounceFiles;

    public bool IsBouncing => _bounce is not null;

    /// <summary>
    /// Bounces the open session to files in the background (faster than real time, below the desk's priority).
    /// Progress shows in <see cref="Status"/>; the result goes in its note.
    /// </summary>
    public void Bounce(BounceOptions o)
    {
        StudioSession s;
        string dir;
        Take take;
        lock (_gate)
        {
            if (_session is null || _dir is null || _take is null) throw new InvalidOperationException("Open a recording in Studio first.");
            if (_bounce is not null) throw new InvalidOperationException("A bounce is already going.");
            s = _session.Copy();
            dir = _dir;
            take = _take;
            _bounce = new CancellationTokenSource();
            _bounceProgress = 0;
            _note = null;
        }
        if (_tape.Recording)
        {
            _bounce = null;
            throw new InvalidOperationException("The desk is recording. Bounce when the recording stops.");
        }
        var ct = _bounce.Token;
        var t = new Thread(() =>
        {
            string note;
            try
            {
                var r = StudioBounce.Run(dir, take, s, o, MakeMix, Multitrack.SafeName, p => _bounceProgress = (float)p, ct);
                _bounceFolder = o.Folder;
                _bounceFiles = r.Files.Select(Path.GetFileName).OfType<string>().ToArray();
                note = (r.Files.Count == 1 ? $"Bounced to {r.Files[0]}" : $"Bounced {r.Files.Count} files to {o.Folder}") +
                       (double.IsFinite(r.Lufs) ? $" ({r.Lufs:0.0} LUFS, peak {r.TruePeak:0.0} dBTP)." : ".");
            }
            catch (OperationCanceledException) { note = "The bounce was stopped. Files finished before it stopped are kept."; }
            catch (Exception ex) { note = "The bounce stopped: " + ex.Message; }
            lock (_gate)
            {
                _note = note;
                _bounce = null;
            }
            _log(note);
            Changed?.Invoke();
        }) { IsBackground = true, Name = "NEX-Audio Studio bounce", Priority = ThreadPriority.BelowNormal };
        t.Start();
        Changed?.Invoke();
    }

    public void CancelBounce() => _bounce?.Cancel();

    /// <summary>A fresh copy of Studio's mixer for the session (for a bounce), with its own plug-ins, closed after.</summary>
    private (MixEngine? Mix, Action Done) MakeMix(StudioSession s)
    {
        if (s.Mix is not { Length: > 0 } json || MixState.FromJson(json) is not { } m) return (null, () => { });
        var rate = StudioOps.Rate(s);
        var made = new List<Processor>();
        var mix = new MixEngine(Math.Max(MixState.ChannelCount, s.Tracks.Select(t => t.Input).DefaultIfEmpty(0).Max()), MixState.OutputCount, BlockFrames, rate,
            item =>
            {
                var p = _plugins?.Invoke(item, rate, BlockFrames);
                if (p is not null) made.Add(p);
                return p;
            });
        mix.Load(m);
        return (mix, () =>
        {
            foreach (var p in made) (p as IDisposable)?.Dispose();
        });
    }

    public const string TakesFolder = "studio-takes";

    /// <summary>The recording has stopped: its files are finished and its takes go into the session (one undo step).</summary>
    private void FinishRecording(Voice v, VoiceRec rec)
    {
        rec.Session.Finish();
        var frames = rec.Session.FramesWritten;
        if (rec.Start < 0 || frames <= 0)
        {
            _note = "Nothing was recorded (the sound did not start).";
            return;
        }
        var files = rec.Session.Take.Tracks.Select(t => (t.Input, Path.Combine(rec.Folder, t.File), frames)).ToList();
        var r = new StudioRecording(rec.Folder, files, rec.Start, rec.Latency, rec.LoopFrom, rec.LoopTo, rec.PunchIn, rec.PunchOut);
        var names = rec.Session.Take.Tracks.ToDictionary(t => t.Input, t => t.Name);
        var added = 0;
        try
        {
            Edit(s =>
            {
                added = StudioTakes.Place(s, r, i => names.GetValueOrDefault(i, $"Ch {i}"));
                return added > 0;
            }, "Record take");
        }
        catch (Exception ex)
        {
            _note = "The takes were recorded but could not be added: " + ex.Message;
            return;
        }
        _note = added == 0 ? "The recording was too short to keep (nothing inside the punch or loop stretch)." : null;
        _log($"Studio recorded {added} take{(added == 1 ? "" : "s")}.");
    }

    /// <summary>A Studio recording riding on a playback.</summary>
    private sealed class VoiceRec(Multitrack.RecSession session, string folder, int[] inputs, long loopFrom, long loopTo, long punchIn, long punchOut, long latency)
    {
        public Multitrack.RecSession Session { get; } = session;
        public string Folder { get; } = folder;
        public int[] Inputs { get; } = inputs;
        public long LoopFrom { get; } = loopFrom;
        public long LoopTo { get; } = loopTo;
        public long PunchIn { get; } = punchIn;
        public long PunchOut { get; } = punchOut;
        public long Latency { get; } = latency;
        /// <summary>The unrolled timeline position of the first block recorded (set by the sound thread), -1 before.</summary>
        public long Start = -1;
    }

    /// <summary>Stops where it is (press Play to go on from there). Stopping a Studio recording keeps its takes.</summary>
    public void Stop()
    {
        var v = _voice;
        if (v is null) return;
        _voice = null;
        if (v.Rec is { } rec) FinishRecording(v, rec);
        Interlocked.Exchange(ref _position, Math.Min(v.Position, v.Length));
        if (v.Underruns > 0) _note = $"The disk fell behind {v.Underruns} times while playing.";
        if (v.Missing.Count > 0) _note = "Some files could not be found: " + string.Join(", ", v.Missing.Take(4));
        v.Dispose();
        Changed?.Invoke();
    }

    public void Seek(double seconds)
    {
        var rate = SessionRate;
        var to = (long)Math.Max(0, seconds * rate);
        StudioSession? s;
        lock (_gate) s = _session;
        if (s is null) return;
        to = Math.Min(to, s.Length);
        if (_voice is { Rec: not null }) return;
        if (_voice is { } v)
        {
            string dir;
            Take take;
            lock (_gate)
            {
                dir = _dir!;
                take = _take!;
            }
            Start(dir, take, s, to);
        }
        else Interlocked.Exchange(ref _position, to);
        Changed?.Invoke();
    }

    private double SessionRate
    {
        get
        {
            lock (_gate) return _session?.SampleRate > 0 ? _session.SampleRate : _rate > 0 ? _rate : 48000;
        }
    }

    private const int MaxUndo = 200;
    private readonly List<(StudioSession Session, string Label)> _undo = [];
    private readonly List<(StudioSession Session, string Label)> _redo = [];
    private string? _mergeKey;
    private DateTime _mergeAt;

    /// <summary>
    /// Makes one change to the session, saves it and plays it from the next block. <paramref name="label"/> is what
    /// Undo will say. Changes with the same <paramref name="merge"/> key less than two seconds apart (a level slider
    /// being dragged) make one undo step.
    /// </summary>
    public bool Edit(Func<StudioSession, bool> change, string label = "Change", string? merge = null)
    {
        StudioSession copy;
        string dir;
        lock (_gate)
        {
            if (_session is null || _dir is null) throw new InvalidOperationException("Open a recording in Studio first.");
            copy = _session.Copy();
            if (!change(copy)) return false;
            var now = DateTime.UtcNow;
            if (merge is null || merge != _mergeKey || now - _mergeAt > TimeSpan.FromSeconds(2) || _undo.Count == 0)
            {
                _undo.Add((_session, label));
                if (_undo.Count > MaxUndo) _undo.RemoveAt(0);
            }
            _mergeKey = merge;
            _mergeAt = now;
            _redo.Clear();
            copy.Rev = _session.Rev + 1;
            _session = copy;
            dir = _dir;
        }
        Commit(copy, dir);
        return true;
    }

    /// <summary>Takes the last change back. False when there is nothing to undo.</summary>
    public bool Undo() => Step(_undo, _redo);

    public bool Redo() => Step(_redo, _undo);

    private bool Step(List<(StudioSession Session, string Label)> from, List<(StudioSession Session, string Label)> to)
    {
        StudioSession next;
        string dir;
        lock (_gate)
        {
            if (_session is null || _dir is null || from.Count == 0) return false;
            var (s, label) = from[^1];
            from.RemoveAt(from.Count - 1);
            to.Add((_session, label));
            next = s.Copy();
            next.Rev = _session.Rev + 1;
            _session = next;
            _mergeKey = null;
            dir = _dir;
        }
        Commit(next, dir);
        return true;
    }

    private void Commit(StudioSession copy, string dir)
    {
        try { copy.Save(dir); }
        catch (Exception ex)
        {
            _note = "Studio could not save the change: " + ex.Message;
            _log(_note);
        }
        SyncMix(copy);
        if (_voice is { } v)
        {
            v.Renderer.Mix = _mix;
            v.Renderer.Session = copy;
            v.Length = copy.Length;
        }
        Changed?.Invoke();
    }

    /// <summary>Called a few times a second: stops at the end, and keeps the screen's clock going.</summary>
    public void Tick()
    {
        var v = _voice;
        if (v is null) return;
        if (v.Ended && v.Ring.Count == 0) Stop();
        else Changed?.Invoke();
    }

    public StudioStatus Status
    {
        get
        {
            lock (_gate)
            {
                if (_session is null) return StudioStatus.Empty with { OutputLeft = _outLeft, SampleRate = _rate };
                var rate = _session.SampleRate > 0 ? _session.SampleRate : _rate > 0 ? _rate : 48000;
                var v = _voice;
                var pos = v is not null ? Math.Min(v.Position, v.Length) : Interlocked.Read(ref _position);
                return new StudioStatus(v is null ? StudioState.Stopped : StudioState.Playing, _take?.Id, _take?.Name, _dir, _session.Rev,
                    pos / rate, _session.Length / rate, _outLeft, v?.Underruns ?? 0, _note, _rate,
                    _undo.Count > 0 ? _undo[^1].Label : null, _redo.Count > 0 ? _redo[^1].Label : null,
                    _session.Mix is { Length: > 0 }, v is null ? null : (float[])v.Renderer.Levels.Clone(),
                    v?.Rec is not null, v?.Rec?.Inputs, v?.Rec is not null && v.Loops ? v.Pass : 0,
                    _bounce is not null ? _bounceProgress : -1, _bounceFolder, _bounceFiles);
            }
        }
    }

    public void Dispose() => Stop();

    /// <summary>One run of playback from a point: its own thread renders ahead into a ring the sound thread reads.</summary>
    private sealed class Voice : IDisposable
    {
        private readonly Thread _thread;
        private readonly Action<string> _log;
        private volatile bool _stop;

        public Voice(StudioRenderer renderer, long from, int ringFrames, int maxFrames, int outLeft, long length, Action<string> log,
            long loopFrom = -1, long loopTo = -1)
        {
            Renderer = renderer;
            Start = from;
            LoopFrom = loopFrom;
            LoopTo = loopTo;
            OutLeft = outLeft;
            Length = length;
            _log = log;
            Ring = new SampleRing(ringFrames * 2);
            Scratch = new float[Math.Max(maxFrames, 64) * 2];
            // Below the desk's own threads: if the PC is short of time, Studio waits, the live sound does not.
            _thread = new Thread(Run) { IsBackground = true, Name = "NEX-Audio Studio", Priority = ThreadPriority.BelowNormal };
            _thread.Start();
        }

        public StudioRenderer Renderer { get; }
        public long Start { get; }
        public volatile int OutLeft;
        public long Length;
        public SampleRing Ring { get; }
        public float[] Scratch { get; }
        public long Played;
        public long Underruns;
        public volatile bool Ended;
        public volatile bool Primed;
        public List<string> Missing => Renderer.Missing;
        public long LoopFrom { get; }
        public long LoopTo { get; }
        public bool Loops => LoopFrom >= 0 && LoopTo > LoopFrom && Start < LoopTo;
        /// <summary>Studio's recording riding on this playback, if any.</summary>
        public VoiceRec? Rec { get; init; }
        /// <summary>Where on the timeline the sound being heard now is (going round the loop, if there is one).</summary>
        public long Position => Map(Start + Interlocked.Read(ref Played));
        /// <summary>Which time round the loop (from 1).</summary>
        public int Pass
        {
            get
            {
                var u = Start + Interlocked.Read(ref Played);
                return !Loops || u < LoopTo ? 1 : 2 + (int)((u - LoopTo) / (LoopTo - LoopFrom));
            }
        }

        /// <summary>A position counted straight on (through every time round the loop) as a place on the timeline.</summary>
        public long Map(long unrolled) => Loops && unrolled >= LoopTo ? LoopFrom + (unrolled - LoopTo) % (LoopTo - LoopFrom) : unrolled;

        private void Run()
        {
            var l = new float[BlockFrames];
            var r = new float[BlockFrames];
            var inter = new float[BlockFrames * 2];
            var at = Start;
            try
            {
                while (!_stop)
                {
                    var end = Interlocked.Read(ref Length);
                    var pos = Map(at);
                    if (!Loops && pos >= end)
                    {
                        Ended = true;
                        Primed = true;
                        Thread.Sleep(10);
                        continue;
                    }
                    if (Ring.Free < BlockFrames * 2)
                    {
                        Primed = true;
                        Thread.Sleep(2);
                        continue;
                    }
                    // Going round a loop, a block stops at the loop's end; the next starts at its start.
                    var n = (int)Math.Min(BlockFrames, Loops ? LoopTo - pos : end - pos);
                    Renderer.Render(pos, n, l, r);
                    for (var i = 0; i < n; i++)
                    {
                        inter[i * 2] = l[i];
                        inter[i * 2 + 1] = r[i];
                    }
                    Ring.Write(inter, 0, n * 2);
                    at += n;
                }
            }
            catch (Exception ex)
            {
                _log("Studio playback stopped: " + ex.Message);
                Ended = true;
            }
        }

        public void Dispose()
        {
            _stop = true;
            _thread.Join(TimeSpan.FromSeconds(2));
            Renderer.Dispose();
        }
    }
}
