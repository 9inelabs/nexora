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
    double SampleRate)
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

    public StudioPlayer(Multitrack tape, string dataDir, Action<string>? log = null, Func<IReadOnlyList<ChannelLook>>? looks = null)
    {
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

    /// <summary>Sound thread, after the desk's mix: Studio's two outputs play the session instead of what the desk sent there.</summary>
    public void Process(float[][] outs, int frames)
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
        lock (_gate)
        {
            _dir = dir;
            _take = take;
            _session = session;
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

    private void Start(string dir, Take take, StudioSession s, long from)
    {
        var v = new Voice(new StudioRenderer(dir, take, s), from, Math.Max(BlockFrames * 8, _maxFrames * 6), _maxFrames, _outLeft, s.Length, _log);
        Interlocked.Exchange(ref _position, from);
        var old = _voice;
        _voice = v;
        old?.Dispose();
    }

    /// <summary>Stops where it is (press Play to go on from there).</summary>
    public void Stop()
    {
        var v = _voice;
        if (v is null) return;
        _voice = null;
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

    /// <summary>
    /// Changes the open session (a track's level, a marker). The change is saved beside the recording, reaches the
    /// sound within a few milliseconds, and the screens read the session again.
    /// </summary>
    public void Edit(Func<StudioSession, bool> change)
    {
        StudioSession copy;
        string dir;
        lock (_gate)
        {
            if (_session is null || _dir is null) throw new InvalidOperationException("Open a recording in Studio first.");
            copy = _session.Copy();
            if (!change(copy)) return;
            copy.Rev = _session.Rev + 1;
            _session = copy;
            dir = _dir;
        }
        try { copy.Save(dir); }
        catch (Exception ex)
        {
            _note = "Studio could not save the change: " + ex.Message;
            _log(_note);
        }
        if (_voice is { } v)
        {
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
                    pos / rate, _session.Length / rate, _outLeft, v?.Underruns ?? 0, _note, _rate);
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

        public Voice(StudioRenderer renderer, long from, int ringFrames, int maxFrames, int outLeft, long length, Action<string> log)
        {
            Renderer = renderer;
            Start = from;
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
        public long Position => Start + Interlocked.Read(ref Played);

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
                    if (at >= end)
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
                    var n = (int)Math.Min(BlockFrames, end - at);
                    Renderer.Render(at, n, l, r);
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
