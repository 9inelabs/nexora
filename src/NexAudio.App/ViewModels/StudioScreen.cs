using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NexAudio.App.Controls;
using Nexora.Audio.Record;
using Nexora.Audio.Studio;

namespace NexAudio.App.ViewModels;

/// <summary>
/// Studio, the multitrack editor: the timeline of a recording, recording onto it during the service, markers,
/// and listening back through Studio's own player. The session itself lives in the engine (which saves it beside
/// the recording); this screen reads it and the waveform overviews straight from the recording's folder.
/// </summary>
public sealed partial class StudioScreen : ObservableObject
{
    private readonly NexAudioViewModel _vm;
    private readonly DispatcherTimer _frame;
    private readonly Dictionary<string, (byte[] Peaks, long Length)> _peaks = [];
    private readonly HashSet<string> _building = [];
    private StudioStatus _st = StudioStatus.Empty;
    private TapeStatus _tape = TapeStatus.Empty;
    private StudioSession? _session;
    private string? _sessionKey;
    private DateTime _statusAt = DateTime.UtcNow;
    private DateTime _peaksReadAt = DateTime.MinValue;
    private bool _fitPending = true;
    /// <summary>The last zoom was Fit: a change of window size fits again, until someone zooms or scrolls.</summary>
    private bool _fitted;

    public StudioScreen(NexAudioViewModel vm)
    {
        _vm = vm;
        // The playhead glides between the engine's reports, and a recording's waveforms grow, a few times a second.
        _frame = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Frame());
        _frame.Start();
    }

    // ---- What the engine says ----------------------------------------------------------------------

    internal void Apply(StudioStatus st, TapeStatus tape, double outputs, IReadOnlyList<string> outputNames)
    {
        var wasRecording = IsRecording;
        _st = st;
        _tape = tape;
        _statusAt = DateTime.UtcNow;
        if (!IsPlaying || Math.Abs(Playhead - st.Position) > 0.25) Playhead = IsRecording ? tape.Position : st.Position;
        BuildOutputs((int)outputs, outputNames);
        BuildSessions(tape);

        var key = IsRecording ? "rec:" + tape.TakeId : st.Dir is null ? null : st.Dir + "|" + st.Rev;
        if (key != _sessionKey)
        {
            var newSession = _sessionKey?.Split('|')[0] != key?.Split('|')[0];
            _sessionKey = key;
            if (newSession)
            {
                _fitPending = true;
                SelectedClip = null;
            }
            Reload();
        }
        else if (IsRecording) RefreshRecording();
        if (wasRecording != IsRecording) _fitPending = true;
        foreach (var p in Watched) OnPropertyChanged(p);
        RaiseUndo();
        RaiseMixer();
        RaiseTakes();
        BounceWhat ??= BounceWhats[0];
        BounceLoudness ??= BounceLoudnesses[0];
        BounceFormat ??= BounceFormats[0];
        RaiseBounce();
        ApplyMixLevels();
    }

    private static readonly string[] Watched =
    [
        nameof(IsOpen), nameof(IsEmpty), nameof(IsRecording), nameof(IsPlaying), nameof(CanEdit), nameof(Title), nameof(Eyebrow), nameof(Clock),
        nameof(LengthText), nameof(Note), nameof(HasNote), nameof(PlayOnText), nameof(CanRecord), nameof(RecordingFacts), nameof(LockText),
        nameof(DiskText), nameof(ArmedText), nameof(Underruns), nameof(IsRemote), nameof(CanBeStudioOnly), nameof(ShowRecord),
    ];

    public bool IsRecording => _tape.State == TapeState.Recording;
    public bool IsOpen => _st.State != StudioState.Closed || IsRecording;
    public bool IsEmpty => !IsOpen;
    public bool IsPlaying => _st.State == StudioState.Playing;
    /// <summary>While the desk records, Studio only takes markers.</summary>
    public bool CanEdit => _st.State != StudioState.Closed && !IsRecording && !_st.Recording;
    public bool CanRecord => _tape.Ready && !_tape.Playback && !IsRecording;
    public bool ShowRecord => !_vm.StudioOnly && !IsRecording && !_st.Recording;
    public bool StudioOnly
    {
        get => _vm.StudioOnly;
        set => _vm.StudioOnly = value;
    }
    public bool CanBeStudioOnly => _vm.CanBeStudioOnly;
    public bool IsRemote => _vm.IsRemoteDesk;
    public string RemoteText => "This NEX-Audio is an admin remote for the sound PC. Studio works on the PC that holds the recordings: open it there, or export a recording to a USB stick and bring it in on a Studio-only PC.";

    internal void StudioOnlyChanged()
    {
        OnPropertyChanged(nameof(StudioOnly));
        OnPropertyChanged(nameof(ShowRecord));
    }

    public string Title => IsRecording ? _tape.TakeName ?? "Recording" : _st.Name ?? "No recording open";
    public string Eyebrow => IsRecording ? "RECORDING" : _st.State == StudioState.Closed ? "STUDIO" : Session?.Session ?? "STUDIO";
    public string Clock => Timeline.Clock(Playhead) + (IsRecording ? "" : "." + ((int)(Playhead * 1000 % 1000)).ToString("000", CultureInfo.InvariantCulture));
    public string LengthText => IsRecording ? "" : _st.Length > 0 ? "of " + Timeline.Clock(_st.Length) : "";
    public string Note => _st.Note ?? "";
    public bool HasNote => _st.Note is { Length: > 0 };
    public long Underruns => _st.Underruns;
    public string LockText => "The desk is recording. Studio is taking markers only: nothing here can change the sound in the room or the stream.";

    /// <summary>The recording's facts, while it records.</summary>
    public string RecordingFacts
    {
        get
        {
            var s = _tape.Settings;
            var tracks = (s.Armed?.Count ?? 0) + (s.RecordMain ? 2 : 0);
            return $"{(s.Format == RecordFormat.Pcm24 ? "24-bit" : "32-bit float")} WAV at {(_tape.SampleRate > 0 ? _tape.SampleRate : 48000) / 1000:0.#} kHz · " +
                   (s.Tap == RecordTap.Processed ? "after EQ and dynamics" : "straight from the X32");
        }
    }

    public string DiskText => _tape.FreeGb <= 0 ? "" : $"{_tape.FreeGb:0} GB free · room for about {Hours(_tape.MinutesLeft)}";
    public string ArmedText => $"{_tape.Settings.Armed?.Count ?? _tape.Inputs} channels{(_tape.Settings.RecordMain ? " + main L R" : "")} armed";

    private static string Hours(double minutes) => minutes >= 120 ? $"{minutes / 60:0} hours" : minutes >= 60 ? "1 hour" : $"{minutes:0} minutes";

    private TakeInfo? Session => _tape.Takes.FirstOrDefault(t => t.Id == (IsRecording ? _tape.TakeId : _st.TakeId));

    // ---- Sessions to open --------------------------------------------------------------------------

    public ObservableCollection<object> Sessions { get; } = [];
    private string _sessionsKey = "";

    private void BuildSessions(TapeStatus t)
    {
        var key = string.Join("|", t.Takes.Select(x => x.Id + x.Name + x.Session + x.Open));
        if (key == _sessionsKey) return;
        _sessionsKey = key;
        Sessions.Clear();
        foreach (var g in t.Takes.GroupBy(x => x.Session))
        {
            Sessions.Add(new StudioSessionHeading(g.Key));
            foreach (var x in g) Sessions.Add(new StudioSessionRow(x, this));
        }
    }

    public bool NoRecordings => _tape.Takes.Count == 0;

    internal void Open(TakeInfo t) => Send("studio.open", new() { ["id"] = t.Id });

    // ---- Outputs -----------------------------------------------------------------------------------

    public ObservableCollection<StudioOutputChoice> OutputChoices { get; } = [];
    private string _outputsKey = "";
    private bool _settingOutput;

    private void BuildOutputs(int outputs, IReadOnlyList<string> names)
    {
        var key = outputs + "|" + string.Join(",", names) + "|" + _st.OutputLeft;
        if (key == _outputsKey) return;
        _outputsKey = key;
        _settingOutput = true;
        OutputChoices.Clear();
        OutputChoices.Add(new StudioOutputChoice(-1, "Nowhere yet: pick a pair"));
        for (var l = 0; l + 1 < outputs; l += 2)
        {
            var a = l < names.Count && names[l].Length > 0 ? names[l] : $"Out {l + 1}";
            var b = l + 1 < names.Count && names[l + 1].Length > 0 ? names[l + 1] : $"Out {l + 2}";
            OutputChoices.Add(new StudioOutputChoice(l, $"{l + 1}–{l + 2}  {a} / {b}"));
        }
        PlayOn = OutputChoices.FirstOrDefault(c => c.Left == _st.OutputLeft) ?? OutputChoices[0];
        _settingOutput = false;
        OnPropertyChanged(nameof(PlayOnText));
    }

    [ObservableProperty] private StudioOutputChoice? _playOn;

    partial void OnPlayOnChanged(StudioOutputChoice? value)
    {
        if (_settingOutput || value is null || value.Left == _st.OutputLeft) return;
        Send("studio.output", new() { ["left"] = value.Left.ToString(CultureInfo.InvariantCulture) });
    }

    public string PlayOnText => _st.OutputLeft < 0 ? "Pick where Studio plays" : $"Plays on outputs {_st.OutputLeft + 1}–{_st.OutputLeft + 2}";

    // ---- The timeline ------------------------------------------------------------------------------

    [ObservableProperty] private TimelineData _data = TimelineData.Empty;
    [ObservableProperty] private long _revision;
    [ObservableProperty] private double _pxPerSecond = 2;
    [ObservableProperty] private double _scrollSeconds;
    [ObservableProperty] private double _playhead;
    [ObservableProperty] private double _viewWidth = 1000;
    [ObservableProperty] private bool _follow = true;
    public ObservableCollection<StudioTrackRow> Tracks { get; } = [];
    public ObservableCollection<StudioMarkerRow> Markers { get; } = [];
    public double LaneHeight => 56;

    public double ScrollMax => Math.Max(0, Data.Length + 10 - ViewWidth / Math.Max(1e-6, PxPerSecond));
    public double ViewSeconds => ViewWidth / Math.Max(1e-6, PxPerSecond);

    partial void OnPxPerSecondChanged(double value) => RaiseScroll();
    partial void OnViewWidthChanged(double value)
    {
        if (_fitPending || (_fitted && !IsPlaying && !IsRecording)) Fit();
        RaiseScroll();
    }

    partial void OnPlayheadChanged(double value) => OnPropertyChanged(nameof(Clock));

    private void RaiseScroll()
    {
        OnPropertyChanged(nameof(ScrollMax));
        OnPropertyChanged(nameof(ViewSeconds));
    }

    /// <summary>Reads the session (or the recording going now) again, and rebuilds what the timeline draws.</summary>
    private void Reload()
    {
        if (IsRecording)
        {
            _session = null;
            BuildRecording();
        }
        else if (_st.Dir is { } dir && StudioSession.Load(dir) is { } s)
        {
            _session = s;
            BuildSession(dir, s);
        }
        else
        {
            _session = null;
            Data = TimelineData.Empty;
            Tracks.Clear();
            Markers.Clear();
            MixStrips.Clear();
            MixReturns.Clear();
        }
        if (_fitPending) Fit();
        RaiseScroll();
        Revision++;
    }

    private void BuildSession(string dir, StudioSession s)
    {
        var take = Session;
        var rate = s.SampleRate > 0 ? s.SampleRate : 48000;
        var anySolo = StudioGroups.AnySolo(s);
        var data = new TimelineData { Rate = rate, Length = s.Length / (double)rate, SourceLength = s.SourceFrames > 0 ? s.SourceFrames / (double)rate : double.MaxValue };
        var rows = new List<StudioTrackRow>();
        var shownFolders = new HashSet<string>();
        TimelineClip ClipOf(StudioTrack t, StudioClip c, string laneId, string? name = null)
        {
            var file = c.File is { Length: > 0 } f ? Path.Combine(dir, f) : FileOf(dir, take, c.Source);
            if (file is not null) BuildPeaksLater(file);
            return new TimelineClip
            {
                TrackId = laneId, ClipId = c.Id, Name = name ?? (c.Name.Length > 0 ? c.Name : t.Name), Start = c.Start / (double)rate, Length = c.Length / (double)rate,
                Offset = c.Offset, Peaks = file is null ? [] : PeaksOf(file), Gain = Math.Pow(10, c.GainDb / 20), FadeIn = c.FadeIn / (double)rate,
                FadeOut = c.FadeOut / (double)rate, Muted = c.Mute,
            };
        }
        foreach (var t in s.Tracks)
        {
            var folder = s.Folder(t.Folder);
            if (folder is not null && shownFolders.Add(folder.Id))
            {
                // The folder's own lane: every clip of its tracks, together, to see where they play (closed, it is all there is).
                var inside = s.Tracks.Where(x => x.Folder == folder.Id).ToList();
                var fc = TrackColour(folder.Colour, inside[0].Input);
                var fid = FolderLane + folder.Id;
                var flane = FolderLaneOf(folder, fid, fc, !inside.Any(x => StudioGroups.Heard(s, x, anySolo)), rate);
                foreach (var x in inside)
                    foreach (var c in x.Clips)
                        flane.Clips.Add(ClipOf(x, c, fid, folder.Name));
                data.Lanes.Add(flane);
                rows.Add(StudioTrackRow.ForFolder(folder, inside.Count, fc, this));
            }
            if (folder is { Open: false }) continue;
            var colour = TrackColour(t.Colour, t.Input);
            var lane = TrackLane(t, t.Id, colour, !StudioGroups.Heard(s, t, anySolo), rate);
            foreach (var c in t.Clips) lane.Clips.Add(ClipOf(t, c, t.Id));
            data.Lanes.Add(lane);
            rows.Add(new StudioTrackRow(t, colour, this) { InFolder = folder is not null, Link = StudioGroups.LinkOf(s, t.Id), TakeCount = t.Takes.Count, TakesOpen = t.TakesOpen });
            // Its takes, in lanes under it: click one to pick it, Shift + drag along it to pick a part for the best take.
            if (t.TakesOpen)
                foreach (var k in t.Takes)
                {
                    var kid = TakeLane + t.Id + ":" + k.Id;
                    var klane = new TimelineLane { TrackId = kid, Colour = colour, Summary = true, Dim = true };
                    foreach (var c in k.Clips) klane.Clips.Add(ClipOf(t, c, kid, k.Name));
                    data.Lanes.Add(klane);
                    rows.Add(StudioTrackRow.ForTake(k, t, colour, folder is not null, this));
                }
        }
        foreach (var m in s.Markers)
            data.Markers.Add(new TimelineMarker { Id = m.Id, Name = m.Name, At = m.Frame / (double)rate, Colour = MarkerColour(m.Kind) });
        Data = data;
        Sync(Tracks, rows);
        Sync(Markers, s.Markers.Select(m => new StudioMarkerRow(m.Id, m.Name, m.Kind, m.Frame / (double)rate, this)).ToList());
        PruneSelection(s);
        RaiseEditing();
        BuildMixer(s);
        if (SelectedTrack is null || (s.Track(SelectedTrack) is null && FolderOf(SelectedTrack) is null && TakeOf(SelectedTrack) is null)) SelectedTrack = s.Tracks.FirstOrDefault()?.Id;
        BuildGroups(s);
        RaiseSelection();
    }

    /// <summary>The recording going now: a lane per armed channel, growing to the right as it records.</summary>
    private void BuildRecording()
    {
        var take = Session;
        var rate = _tape.SampleRate > 0 ? _tape.SampleRate : 48000;
        var data = new TimelineData { Rate = rate, Length = _tape.Position };
        var rows = new List<StudioTrackRow>();
        var n = 0;
        foreach (var tr in (take?.TrackList ?? []).OrderBy(t => t.Input == 0 ? int.MaxValue : t.Input))
        {
            var colour = TrackColour(_vm.ChannelColourHex(tr.Input), tr.Input);
            var file = take is null ? null : Path.IsPathRooted(tr.File) ? tr.File : Path.Combine(take.Dir, tr.File);
            var lane = new TimelineLane { TrackId = "r" + (++n), Colour = colour };
            lane.Clips.Add(new TimelineClip
            {
                TrackId = lane.TrackId, ClipId = "rec" + n, Name = tr.Name, Start = 0, Length = _tape.Position, Peaks = file is null ? [] : PeaksOf(file, live: true), Live = true,
            });
            data.Lanes.Add(lane);
            rows.Add(new StudioTrackRow(new StudioTrack { Id = lane.TrackId, Input = tr.Input, Name = tr.Name }, colour, this, recording: true));
        }
        foreach (var m in take?.Markers ?? [])
            data.Markers.Add(new TimelineMarker { Id = "", Name = m.Name, At = m.Frame / (double)rate, Colour = MarkerColour(m.Kind) });
        Data = data;
        Sync(Tracks, rows);
        Sync(Markers, (take?.Markers ?? []).Select(m => new StudioMarkerRow("", m.Name, m.Kind, m.Frame / (double)rate, this)).ToList());
        SelectedClip = null;
        RaiseSelection();
    }

    /// <summary>While recording: the clips grow and the waveforms are read again, about twice a second.</summary>
    private void RefreshRecording()
    {
        if (Data.Lanes.Count == 0 || (Session?.Markers?.Count ?? 0) != Data.Markers.Count)
        {
            Reload();
            return;
        }
        Data.Length = _tape.Position;
        if (DateTime.UtcNow - _peaksReadAt > TimeSpan.FromMilliseconds(450))
        {
            _peaksReadAt = DateTime.UtcNow;
            var take = Session;
            var files = (take?.TrackList ?? []).OrderBy(t => t.Input == 0 ? int.MaxValue : t.Input)
                .Select(tr => Path.IsPathRooted(tr.File) ? tr.File : Path.Combine(take!.Dir, tr.File)).ToList();
            for (var i = 0; i < Data.Lanes.Count && i < files.Count; i++)
                Data.Lanes[i].Clips[0].Peaks = PeaksOf(files[i], live: true);
        }
        foreach (var l in Data.Lanes)
            foreach (var c in l.Clips) c.Length = _tape.Position;
        Revision++;
    }

    private static string? FileOf(string dir, TakeInfo? take, int source)
    {
        var tr = take?.TrackList?.FirstOrDefault(t => t.Input == source);
        if (tr is null) return null;
        return Path.IsPathRooted(tr.File) ? tr.File : Path.Combine(dir, tr.File);
    }

    private byte[] PeaksOf(string file, bool live = false)
    {
        if (!live && _peaks.TryGetValue(file, out var p)) return p.Peaks;
        var b = Peaks.Read(file);
        _peaks[file] = (b, b.Length);
        return b;
    }

    /// <summary>Recordings made before Studio (or brought in) get their waveform overviews built in the background.</summary>
    private void BuildPeaksLater(string file)
    {
        if (_building.Contains(file) || !Peaks.NeedsBuilding(file)) return;
        _building.Add(file);
        BuildingText = "Drawing waveforms…";
        _ = Task.Run(() =>
        {
            try { Peaks.Build(file); }
            catch (Exception) { }
        }).ContinueWith(_ => Dispatcher.UIThread.Post(() =>
        {
            _building.Remove(file);
            _peaks.Remove(file);
            if (_building.Count == 0) BuildingText = "";
            foreach (var lane in Data.Lanes)
                foreach (var c in lane.Clips.Where(c => c.Peaks.Length == 0 || c.Peaks.Length < PeaksOf(file).Length))
                    if (_session is not null && FileOf(_st.Dir ?? "", Session, SourceOf(c)) == file)
                        c.Peaks = PeaksOf(file);
            Revision++;
        }));
    }

    private int SourceOf(TimelineClip c) =>
        _session?.Track(c.TrackId)?.Clips.FirstOrDefault(x => x.Id == c.ClipId)?.Source ?? -1;

    [ObservableProperty] private string _buildingText = "";

    private static void Sync<T>(ObservableCollection<T> list, List<T> items)
    {
        list.Clear();
        foreach (var i in items) list.Add(i);
    }

    // ---- The frame clock ---------------------------------------------------------------------------

    private void Frame()
    {
        if (IsPlaying)
        {
            var t = _st.Position + (DateTime.UtcNow - _statusAt).TotalSeconds;
            Playhead = _st.Recording ? t : Math.Min(t, _st.Length);
        }
        else if (IsRecording)
        {
            var t = _tape.Position + Math.Min(1, (DateTime.UtcNow - _statusAt).TotalSeconds);
            Playhead = t;
        }
        else return;
        // Keep the playhead in view: turn the page when it reaches the right-hand edge.
        if (Follow && (Playhead > ScrollSeconds + ViewSeconds * 0.92 || Playhead < ScrollSeconds))
            ScrollSeconds = Math.Max(0, Playhead - ViewSeconds * (IsRecording ? 0.75 : 0.08));
    }

    // ---- Zoom and scroll ---------------------------------------------------------------------------

    /// <summary>The whole session (or the recording so far, with room to grow) fits the width.</summary>
    [RelayCommand]
    private void Fit()
    {
        var len = IsRecording ? Math.Max(_tape.Position * 1.5, 180) : Math.Max(Data.Length, 10);
        if (ViewWidth < 50) return;
        _fitPending = false;
        _fitted = true;
        PxPerSecond = Math.Clamp((ViewWidth - 20) / len, MinZoom, MaxZoom);
        ScrollSeconds = 0;
    }

    private const double MinZoom = 0.02, MaxZoom = 4000;

    [RelayCommand] private void ZoomIn() => ZoomAt(1.5, Playhead);
    [RelayCommand] private void ZoomOut() => ZoomAt(1 / 1.5, Playhead);

    internal void ZoomAt(double factor, double anchor)
    {
        _fitted = false;
        var old = PxPerSecond;
        var next = Math.Clamp(old * factor, MinZoom, MaxZoom);
        // Keep the anchor (the time under the pointer, or the playhead) where it is on the screen.
        var x = (anchor - ScrollSeconds) * old;
        PxPerSecond = next;
        ScrollSeconds = Math.Clamp(anchor - x / next, 0, ScrollMax);
    }

    internal void ScrollBy(double seconds)
    {
        _fitted = false;
        ScrollSeconds = Math.Clamp(ScrollSeconds + seconds, 0, ScrollMax);
    }

    // ---- Transport ---------------------------------------------------------------------------------

    [RelayCommand]
    private void PlayStop()
    {
        if (IsRecording) return;
        Send(IsPlaying ? "studio.stop" : "studio.play");
    }

    [RelayCommand] private void ToStart() => SeekTo(0);
    [RelayCommand] private void Back() => SeekTo(Playhead - 10);
    [RelayCommand] private void Forward() => SeekTo(Playhead + 10);

    internal void SeekTo(double seconds)
    {
        if (IsRecording || _st.State == StudioState.Closed) return;
        seconds = Math.Clamp(seconds, 0, Math.Max(0, _st.Length));
        Playhead = seconds;
        _st = _st with { Position = seconds };
        _statusAt = DateTime.UtcNow;
        Send("studio.seek", new() { ["seconds"] = seconds.ToString("0.###", CultureInfo.InvariantCulture) });
    }

    [RelayCommand]
    private Task Record() => _vm.RecordTapeCommand.ExecuteAsync(null);

    [RelayCommand]
    private void StopRecording() => Send("tape.stop");

    [RelayCommand]
    private void Close() => Send("studio.close");

    /// <summary>Drops a marker: while recording, where the recording has got to; otherwise at the playhead.</summary>
    [RelayCommand]
    private void Marker(string? kind)
    {
        if (_st.State == StudioState.Closed && !IsRecording) return;
        var k = kind ?? "";
        var args = new Dictionary<string, string> { ["kind"] = k, ["name"] = MarkerName(k) };
        if (!IsRecording) args["seconds"] = Playhead.ToString("0.###", CultureInfo.InvariantCulture);
        Send("studio.marker", args);
    }

    private static string MarkerName(string kind) => kind switch
    {
        "worship" => "Worship",
        "word" => "Sermon",
        "prayer" => "Prayer",
        "offering" => "Offering",
        "notices" => "Announcements",
        _ => "",
    };

    // ---- Selection and the details panel -----------------------------------------------------------

    [ObservableProperty] private string? _selectedTrack;
    [ObservableProperty] private string? _selectedClip;

    partial void OnSelectedTrackChanged(string? value) => RaiseSelection();
    partial void OnSelectedClipChanged(string? value)
    {
        RaiseSelection();
        RaiseEditing();
    }

    internal void Select(string track, string? clip)
    {
        SelectedTrack = track;
        SelectedClip = clip;
        SetClips(clip is null ? [] : [clip]);
    }

    private void RaiseSelection()
    {
        foreach (var r in Tracks) r.Selected = r.Id == SelectedTrack || _trackSet.Contains(r.Id);
        RaiseGroups();
        RaiseTakes();
        // While a slider writes a lane, it keeps where the hand put it (the track's own level is not changing).
        if (!Writing || _slidersFor != SelectedTrack)
        {
            _trackGain = Track?.GainDb ?? 0;
            _trackPan = (Track?.Pan ?? 0) * 100;
        }
        _slidersFor = SelectedTrack;
        foreach (var p in new[]
                 {
                     nameof(Track), nameof(HasTrack), nameof(TrackTitle), nameof(TrackSub), nameof(TrackGain), nameof(TrackGainText), nameof(TrackPan), nameof(TrackPanText),
                     nameof(HasClip), nameof(ClipTitle), nameof(ClipStart), nameof(ClipLength), nameof(ClipSource), nameof(ClipGainText), nameof(ClipFades),
                 })
            OnPropertyChanged(p);
    }

    private StudioTrack? Track => SelectedTrack is null ? null : _session?.Track(SelectedTrack);
    private StudioClip? Clip => SelectedClip is null ? null : _session?.Tracks.SelectMany(t => t.Clips).FirstOrDefault(c => c.Id == SelectedClip);
    private double Rate => _session?.SampleRate > 0 ? _session.SampleRate : 48000;

    public bool HasTrack => Track is not null && CanEdit;
    public string TrackTitle => Track?.Name ?? "";
    public string TrackSub => Track is null ? "" : Track.Input == 0 ? "The main mix as the room heard it" : $"Recorded from channel {Track.Input}";

    private double _trackGain, _trackPan;
    private string? _slidersFor;

    public double TrackGain
    {
        get => _trackGain;
        set
        {
            if (Math.Abs(value - _trackGain) < 0.01 || Track is not { } t) return;
            _trackGain = Math.Round(value, 1);
            OnPropertyChanged();
            OnPropertyChanged(nameof(TrackGainText));
            Send("studio.edit", new() { ["what"] = "track.gain", ["id"] = t.Id, ["value"] = _trackGain.ToString(CultureInfo.InvariantCulture), ["linked"] = LinksOn ? "1" : "0", ["write"] = Writing ? "1" : "0" });
        }
    }

    public string TrackGainText => _trackGain <= StudioTrack.MinDb ? "−∞" : $"{_trackGain:+0.0;−0.0;0.0} dB";

    public double TrackPan
    {
        get => _trackPan;
        set
        {
            if (Math.Abs(value - _trackPan) < 0.5 || Track is not { } t) return;
            _trackPan = Math.Round(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(TrackPanText));
            Send("studio.edit", new() { ["what"] = "track.pan", ["id"] = t.Id, ["value"] = (_trackPan / 100).ToString(CultureInfo.InvariantCulture), ["write"] = Writing ? "1" : "0" });
        }
    }

    public string TrackPanText => Math.Abs(_trackPan) < 0.5 ? "Centre" : _trackPan < 0 ? $"{-_trackPan:0} L" : $"{_trackPan:0} R";

    [RelayCommand]
    private void ResetGain()
    {
        _trackGain = 99;
        TrackGain = 0;
    }

    [RelayCommand]
    private void ResetPan()
    {
        _trackPan = 99;
        TrackPan = 0;
    }

    public bool HasClip => Clip is not null && !IsRecording;
    public string ClipTitle => Clip is { } c ? (c.Name.Length > 0 ? c.Name : Track?.Name ?? "") : "";
    public string ClipStart => Clip is { } c ? Timeline.Clock(c.Start / Rate) + "." + ((int)(c.Start / Rate * 1000 % 1000)).ToString("000", CultureInfo.InvariantCulture) : "";
    public string ClipLength => Clip is { } c ? Timeline.Clock(c.Length / Rate) : "";
    public string ClipSource => Clip is { } c ? (c.File is { Length: > 0 } own ? Path.GetFileName(own) : FileOf(_st.Dir ?? "", Session, c.Source) is { } f ? Path.GetFileName(f) : "missing") : "";
    public string ClipGainText => Clip is { } c ? $"{c.GainDb:+0.0;−0.0;0.0} dB" : "";
    public string ClipFades => Clip is { } c ? (c.FadeIn == 0 && c.FadeOut == 0 ? "none" : $"in {c.FadeIn / Rate:0.00} s · out {c.FadeOut / Rate:0.00} s") : "";

    internal void TrackFlag(StudioTrackRow row, string what, bool on)
    {
        if (row.Recording)
        {
            return;
        }
        if (row.IsFolder)
        {
            Op("folder.set", ("folder", row.Id[FolderLane.Length..]), ("field", what), ("value", on ? "true" : "false"));
            return;
        }
        Send("studio.edit", new() { ["what"] = "track." + what, ["id"] = row.Id, ["value"] = on ? "true" : "false", ["linked"] = LinksOn ? "1" : "0" });
    }

    [RelayCommand] private void ClearSolo() => Send("studio.edit", new() { ["what"] = "solo.clear" });
    [RelayCommand] private void ClearMute() => Send("studio.edit", new() { ["what"] = "mute.clear" });

    internal void RenameMarker(StudioMarkerRow m, string name)
    {
        if (m.Id.Length == 0 || name.Trim().Length == 0) return;
        Send("studio.edit", new() { ["what"] = "marker.name", ["id"] = m.Id, ["value"] = name.Trim() });
    }

    internal void DeleteMarker(StudioMarkerRow m)
    {
        if (m.Id.Length == 0) return;
        Send("studio.edit", new() { ["what"] = "marker.delete", ["id"] = m.Id });
    }

    internal void JumpTo(StudioMarkerRow m)
    {
        SeekTo(m.At);
        if (m.At < ScrollSeconds || m.At > ScrollSeconds + ViewSeconds) ScrollSeconds = Math.Clamp(m.At - ViewSeconds * 0.1, 0, ScrollMax);
    }

    internal void MarkerClicked(string id)
    {
        if (Markers.FirstOrDefault(m => m.Id == id) is { } m) JumpTo(m);
    }

    // ---- Colours -----------------------------------------------------------------------------------

    private static readonly string[] Palette = ["#F59E5B", "#F2D06B", "#6CB4F5", "#9BD66B", "#F472B6", "#A78BFA", "#4FD1C5", "#FB7185"];

    internal static Color TrackColour(string hex, int input)
    {
        if (hex.Length > 0 && Color.TryParse(hex, out var c)) return c;
        return input == 0 ? Color.Parse("#E2BE76") : Color.Parse(Palette[(Math.Max(1, input) - 1) / 4 % Palette.Length]);
    }

    internal static Color MarkerColour(string kind) => Color.Parse(kind switch
    {
        "worship" => "#A78BFA",
        "word" => "#4FD1C5",
        "prayer" => "#6CB4F5",
        "offering" => "#F2D06B",
        "notices" => "#F59E5B",
        _ => "#C9CBD0",
    });

    private void Send(string cmd, Dictionary<string, string>? args = null) => _ = _vm.Command(cmd, args);
}

public sealed record StudioSessionHeading(string Title);

public sealed class StudioSessionRow(TakeInfo t, StudioScreen s)
{
    public string Name => t.Name;
    public string Sub => $"{t.StartedUtc.ToLocalTime():ddd d MMM, HH:mm} · {t.Tracks} channels · {Timeline.Clock(t.Seconds)}" +
                         (t.Imported ? " · brought in" : "") + (t.Open ? " · cut short (mend on Soundcheck)" : "");
    public bool CanOpen => !t.Open;
    public IRelayCommand OpenCommand { get; } = new RelayCommand(() => s.Open(t));
}

public sealed record StudioOutputChoice(int Left, string Text)
{
    public override string ToString() => Text;
}

/// <summary>A track in the list beside the timeline.</summary>
public sealed partial class StudioTrackRow : ObservableObject
{
    private readonly StudioScreen _s;

    public StudioTrackRow(StudioTrack t, Color colour, StudioScreen s, bool recording = false)
    {
        _s = s;
        Id = t.Id;
        Name = t.Name;
        Input = t.Input;
        Recording = recording;
        Colour = new SolidColorBrush(colour);
        _solo = t.Solo;
        _mute = t.Mute;
        SoloSafe = t.SoloSafe;
        _sub = recording ? (t.Input == 0 ? "Main mix · recording" : $"Ch {t.Input} · recording") :
            (t.Input == 0 ? "Main mix · to compare" : $"Ch {t.Input}") + (Math.Abs(t.GainDb) > 0.05 ? $" · {t.GainDb:+0.0;−0.0} dB" : "");
    }

    /// <summary>A track folder's heading row (its Id is the folder lane's).</summary>
    public static StudioTrackRow ForFolder(StudioFolder f, int count, Color colour, StudioScreen s)
    {
        var t = new StudioTrack { Id = StudioScreen.FolderLane + f.Id, Name = f.Name, Solo = f.Solo, Mute = f.Mute, Input = -1 };
        return new StudioTrackRow(t, colour, s)
        {
            IsFolder = true,
            Open = f.Open,
            FolderSub = $"Folder · {count} track{(count == 1 ? "" : "s")}" + (Math.Abs(f.GainDb) > 0.05 ? $" · {f.GainDb:+0.0;−0.0} dB" : ""),
        };
    }

    public string Id { get; }
    public string Name { get; }
    public int Input { get; }
    public string Sub => IsFolder || IsTake ? FolderSub : _sub;
    private readonly string _sub;
    private string FolderSub { get; init; } = "";
    public bool IsFolder { get; init; }
    public bool IsTrack => !IsFolder;
    /// <summary>A folder row: showing its tracks.</summary>
    public bool Open { get; init; }
    public string Chevron => Open ? "▾" : "▸";
    public bool InFolder { get; init; }
    public Thickness Indent => InFolder ? new Thickness(14, 0, 0, 0) : default;
    public StudioLink? Link { get; init; }
    public bool HasLink => Link is not null;
    public string LinkName => Link?.Name ?? "";
    public IBrush LinkBrush => Link is { } l && Color.TryParse(l.Colour, out var c) ? new SolidColorBrush(c) : Brushes.Transparent;
    public IBrush LinkBack => Link is { } l && Color.TryParse(l.Colour, out var c) ? new SolidColorBrush(Color.FromArgb(l.On ? (byte)40 : (byte)16, c.R, c.G, c.B)) : Brushes.Transparent;
    public double LinkOpacity => Link is { On: false } ? 0.5 : 1;
    public bool SoloSafe { get; init; }
    /// <summary>A take's row under its track.</summary>
    public bool IsTake { get; init; }
    public bool HasSolo => !IsTake && Editable;
    public int TakeCount { get; init; }
    public bool TakesOpen { get; init; }
    public bool HasTakes => TakeCount > 0 && !IsTake;
    public string TakesText => TakeCount == 1 ? "1 take" : $"{TakeCount} takes";

    public static StudioTrackRow ForTake(StudioTake k, StudioTrack t, Color colour, bool inFolder, StudioScreen s)
    {
        var row = new StudioTrack { Id = StudioScreen.TakeLane + t.Id + ":" + k.Id, Name = k.Name, Input = -1 };
        return new StudioTrackRow(row, colour, s)
        {
            IsTake = true,
            InFolder = true,
            FolderSub = k.Name == StudioTakes.Original ? "Before the takes" : "Take of " + t.Name,
            Faint = 0.75,
        };
    }

    public double Faint { get; init; } = 1;
    public bool Recording { get; }
    public bool Editable => !Recording;
    public IBrush Colour { get; }
    [ObservableProperty] private bool _selected;
    [ObservableProperty] private bool _solo;
    [ObservableProperty] private bool _mute;

    partial void OnSoloChanged(bool value) => _s.TrackFlag(this, "solo", value);
    partial void OnMuteChanged(bool value) => _s.TrackFlag(this, "mute", value);

    [RelayCommand] private void Pick() => _s.Select(Id, null);
    [RelayCommand] private void ToggleOpen() => _s.ToggleFolder(this);
    [RelayCommand] private void ToggleTakes() => _s.ToggleTakes(this);
}

public sealed partial class StudioMarkerRow(string id, string name, string kind, double at, StudioScreen s) : ObservableObject
{
    public string Id { get; } = id;
    public string Kind { get; } = kind;
    public double At { get; } = at;
    public string Time => Timeline.Clock(At);
    public IBrush Colour { get; } = new SolidColorBrush(StudioScreen.MarkerColour(kind));
    public bool Editable => Id.Length > 0;
    [ObservableProperty] private string _name = name;

    /// <summary>The name box lost focus or Enter was pressed.</summary>
    public void Commit() => s.RenameMarker(this, Name);

    [RelayCommand] private void Jump() => s.JumpTo(this);
    [RelayCommand] private void Delete() => s.DeleteMarker(this);
}
