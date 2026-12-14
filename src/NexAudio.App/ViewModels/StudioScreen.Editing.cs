using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NexAudio.App.Controls;
using Nexora.Audio.Studio;

namespace NexAudio.App.ViewModels;

/// <summary>Studio, phase 2: editing clips on the timeline. Every edit goes to the engine, which keeps the undo steps.</summary>
public sealed partial class StudioScreen
{
    // ---- Selection ----------------------------------------------------------------------------------

    private HashSet<string> _clipSet = [];

    /// <summary>The clips picked on the timeline (Ctrl + click adds one). The timeline draws them outlined.</summary>
    public IReadOnlyCollection<string> SelectedClips => _clipSet;
    public int SelectedCount => _clipSet.Count;

    internal void PickClip(string track, string clip, bool add)
    {
        var set = add ? new HashSet<string>(_clipSet) : [];
        var linked = LinkedPick(clip);
        if (add && set.Contains(clip)) set.ExceptWith(linked);
        else set.UnionWith(linked);
        SetClips(set);
        _trackSet.Clear();
        SelectedTrack = track;
        SelectedClip = set.Contains(clip) ? clip : set.FirstOrDefault();
        ClearRangeQuiet();
    }

    private void SetClips(HashSet<string> set)
    {
        _clipSet = set;
        OnPropertyChanged(nameof(SelectedClips));
        RaiseEditing();
    }

    [RelayCommand]
    private void SelectAll()
    {
        if (_session is null || !CanEdit) return;
        SetClips(_session.Tracks.SelectMany(t => t.Clips).Select(c => c.Id).ToHashSet());
        ClearRangeQuiet();
    }

    [RelayCommand]
    private void ClearSelection()
    {
        _trackSet.Clear();
        SetClips([]);
        SelectedClip = null;
        ClearRangeQuiet();
        RaiseEditing();
    }

    /// <summary>After the session changes, keep only the picked clips that are still there.</summary>
    private void PruneSelection(StudioSession s)
    {
        var ids = s.Tracks.SelectMany(t => t.Clips).Select(c => c.Id).ToHashSet();
        if (_clipSet.All(ids.Contains)) return;
        _clipSet = _clipSet.Where(ids.Contains).ToHashSet();
        OnPropertyChanged(nameof(SelectedClips));
        if (SelectedClip is not null && !ids.Contains(SelectedClip)) SelectedClip = _clipSet.FirstOrDefault();
    }

    // ---- The stretch picked with the range tool ----------------------------------------------------

    [ObservableProperty] private bool _rangeTool;
    [ObservableProperty] private bool _snap = true;

    /// <summary>The "Move clips" button: the other side of <see cref="RangeTool"/> (pressing it again leaves it on).</summary>
    public bool MoveTool
    {
        get => !RangeTool && AutoShown == AutoLane.None;
        set
        {
            if (value)
            {
                RangeTool = false;
                AutoShown = AutoLane.None;
            }
            OnPropertyChanged();
        }
    }

    partial void OnRangeToolChanged(bool value)
    {
        if (value) AutoShown = AutoLane.None;
        OnPropertyChanged(nameof(MoveTool));
    }
    [ObservableProperty] private double _rangeFrom = double.NaN;
    [ObservableProperty] private double _rangeTo = double.NaN;
    [ObservableProperty] private IReadOnlyCollection<string>? _rangeTracks;

    public bool HasRange => !double.IsNaN(RangeFrom) && RangeTo > RangeFrom;
    public string RangeText => HasRange
        ? $"{Timeline.Clock(RangeFrom)} to {Timeline.Clock(RangeTo)} · {Duration(RangeTo - RangeFrom)} on {TracksText(RealTracks(RangeTracks))}"
        : "";

    private string TracksText(IReadOnlyCollection<string>? ids) =>
        ids is not { Count: > 0 } || ids.Count == (_session?.Tracks.Count ?? 0) ? "every track" : ids.Count == 1 ? _session?.Track(ids.First())?.Name ?? "1 track" : $"{ids.Count} tracks";

    internal void PickRange(double from, double to, IReadOnlyList<string> tracks)
    {
        RangeFrom = from;
        RangeTo = to;
        RangeTracks = tracks;
        // A stretch on one lane (a take's, say) picks that lane too, so its panel shows.
        if (tracks.Count == 1) SelectedTrack = tracks[0];
        if (HasRange) SetClips([]);
        RaiseEditing();
    }

    private void ClearRangeQuiet()
    {
        RangeFrom = double.NaN;
        RangeTo = double.NaN;
        RangeTracks = null;
    }

    [RelayCommand]
    private void ClearRange()
    {
        ClearRangeQuiet();
        RaiseEditing();
    }

    // ---- Edits --------------------------------------------------------------------------------------

    public bool CanUndo => CanEdit && _st.UndoLabel is not null;
    public bool CanRedo => CanEdit && _st.RedoLabel is not null;
    public string UndoTip => _st.UndoLabel is { } l ? $"Undo: {l} (Ctrl+Z)" : "Nothing to undo";
    public string RedoTip => _st.RedoLabel is { } l ? $"Redo: {l} (Ctrl+Shift+Z)" : "Nothing to redo";
    public bool HasSelection => CanEdit && (_clipSet.Count > 0 || HasRange);
    public bool CanCrossfade => CanEdit && _clipSet.Count == 1;
    public bool HasClips => CanEdit && _clipSet.Count > 0;
    public string SelectionText => AutoHint.Length > 0 ? AutoHint
        : HasRange ? RangeText
        : _clipSet.Count > 1 ? $"{_clipSet.Count} clips picked"
        : _clipSet.Count == 1 ? "1 clip picked"
        : "Click a clip to pick it, Ctrl + click for more, or drag with Shift to pick a stretch of time.";

    [RelayCommand] private void Undo() => Op("undo");
    [RelayCommand] private void Redo() => Op("redo");

    /// <summary>
    /// Cut (S): with a stretch picked, cuts at both its ends; with clips picked, cuts those at the playhead; with
    /// nothing picked, cuts every track at the playhead (for example where the sermon starts).
    /// </summary>
    [RelayCommand]
    private void Cut()
    {
        if (!CanEdit) return;
        if (HasRange)
        {
            var tracks = Join(RealTracks(RangeTracks));
            Op("split", ("at", S(RangeFrom)), ("tracks", tracks));
            Op("split", ("at", S(RangeTo)), ("tracks", tracks));
            return;
        }
        Op("split", ("at", S(Playhead)), ("clips", Join(_clipSet)));
    }

    /// <summary>Delete: the picked clips, or the picked stretch (leaving a gap).</summary>
    [RelayCommand]
    private void Delete()
    {
        if (!CanEdit) return;
        if (HasRange)
        {
            Op("delete.range", ("from", S(RangeFrom)), ("to", S(RangeTo)), ("tracks", Join(RealTracks(RangeTracks))), ("close", "false"));
            ClearRange();
            return;
        }
        if (_clipSet.Count == 0) return;
        Op("delete", ("clips", Join(_clipSet)));
        SetClips([]);
    }

    /// <summary>Delete and close the gap: the picked stretch comes out and everything after it moves up.</summary>
    [RelayCommand]
    private void CloseGap()
    {
        if (!CanEdit || !HasRange) return;
        Op("delete.range", ("from", S(RangeFrom)), ("to", S(RangeTo)), ("tracks", Join(RealTracks(RangeTracks))), ("close", "true"));
        if (Playhead > RangeTo) SeekTo(Playhead - (RangeTo - RangeFrom));
        ClearRange();
    }

    /// <summary>Blends the picked clip into the next one on its track.</summary>
    [RelayCommand]
    private void Crossfade()
    {
        if (!CanCrossfade) return;
        Op("crossfade", ("clip", _clipSet.First()), ("length", S(CrossfadeMs / 1000.0)));
    }

    [ObservableProperty] private double _crossfadeMs = 40;

    [RelayCommand]
    private void ToggleClipMute()
    {
        if (!CanEdit || _clipSet.Count == 0 || _session is null) return;
        var allMuted = _session.Tracks.SelectMany(t => t.Clips).Where(c => _clipSet.Contains(c.Id)).All(c => c.Mute);
        Op("mute", ("clips", Join(_clipSet)), ("on", allMuted ? "false" : "true"));
    }

    // Strip silence: the settings, then the tracks it works on (the stretch's tracks, the picked clips' tracks, or the selected track).
    [ObservableProperty] private double _silenceDb = -45;
    [ObservableProperty] private double _silenceMin = 1.0;
    [ObservableProperty] private double _silencePad = 0.15;

    public string SilenceDbText => $"{SilenceDb:0} dB";
    public string SilenceMinText => $"{SilenceMin:0.0} s";
    public string SilencePadText => $"{SilencePad * 1000:0} ms";
    partial void OnSilenceDbChanged(double value) => OnPropertyChanged(nameof(SilenceDbText));
    partial void OnSilenceMinChanged(double value) => OnPropertyChanged(nameof(SilenceMinText));
    partial void OnSilencePadChanged(double value) => OnPropertyChanged(nameof(SilencePadText));

    private List<string> EditTracks()
    {
        if (HasRange && RangeTracks is { Count: > 0 } rt) return RealTracks(rt);
        if (_clipSet.Count > 0 && _session is not null)
            return _session.Tracks.Where(t => t.Clips.Any(c => _clipSet.Contains(c.Id))).Select(t => t.Id).ToList();
        return SelectedTrack is { } st ? [st] : [];
    }

    public string SilenceTargetText => "Works on " + TracksText(EditTracks()) + ".";

    [RelayCommand]
    private void StripSilence()
    {
        var tracks = EditTracks();
        if (!CanEdit || tracks.Count == 0) return;
        Op("strip.silence", ("tracks", string.Join(',', tracks)), ("threshold", S(SilenceDb)), ("min", S(SilenceMin)), ("pad", S(SilencePad)));
        SetClips([]);
    }

    // ---- From the timeline's pointer -----------------------------------------------------------------

    internal void MoveClips(double delta, string? toTrack)
    {
        if (!CanEdit || _clipSet.Count == 0) return;
        var args = new List<(string, string)> { ("clips", Join(_clipSet)), ("delta", S(delta)) };
        if (toTrack is not null && FolderOf(toTrack) is not null) toTrack = null;
        if (toTrack is not null) args.Add(("to", toTrack));
        Op("move", [.. args]);
        if (toTrack is not null) SelectedTrack = toTrack;
    }

    internal void TrimClip(string clip, bool start, double at)
    {
        if (!CanEdit) return;
        Op(start ? "trim.start" : "trim.end", ("clip", clip), ("at", S(at)));
    }

    internal void FadeClip(string clip, bool fadeIn, double seconds)
    {
        if (!CanEdit) return;
        Op("fades", ("clip", clip), (fadeIn ? "in" : "out", S(seconds)));
    }

    // ---- The picked clip's level and fades in the details panel --------------------------------------

    private double _clipGain;
    private double _fadeInMs, _fadeOutMs;

    public double ClipGain
    {
        get => _clipGain;
        set
        {
            if (Math.Abs(value - _clipGain) < 0.05 || _clipSet.Count == 0) return;
            _clipGain = Math.Round(value, 1);
            OnPropertyChanged();
            OnPropertyChanged(nameof(ClipGainValueText));
            Op("gain", ("clips", Join(_clipSet)), ("db", S(_clipGain)));
        }
    }

    public string ClipGainValueText => $"{_clipGain:+0.0;−0.0;0.0} dB";

    public double FadeInMs
    {
        get => _fadeInMs;
        set
        {
            if (Math.Abs(value - _fadeInMs) < 1 || SelectedClip is not { } c) return;
            _fadeInMs = Math.Round(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(FadeInText));
            Op("fades", ("clip", c), ("in", S(_fadeInMs / 1000)));
        }
    }

    public double FadeOutMs
    {
        get => _fadeOutMs;
        set
        {
            if (Math.Abs(value - _fadeOutMs) < 1 || SelectedClip is not { } c) return;
            _fadeOutMs = Math.Round(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(FadeOutText));
            Op("fades", ("clip", c), ("out", S(_fadeOutMs / 1000)));
        }
    }

    public string FadeInText => FadeText(_fadeInMs);
    public string FadeOutText => FadeText(_fadeOutMs);
    private static string FadeText(double ms) => ms <= 0 ? "none" : ms >= 1000 ? $"{ms / 1000:0.00} s" : $"{ms:0} ms";
    public double FadeMaxMs => Clip is { } c ? Math.Max(10, Math.Min(10000, c.Length / Rate * 1000)) : 10000;
    public bool ClipMuted => Clip?.Mute == true;

    [RelayCommand]
    private void ResetClipGain()
    {
        _clipGain = 99;
        ClipGain = 0;
    }

    private void RaiseUndo()
    {
        foreach (var p in new[] { nameof(CanUndo), nameof(CanRedo), nameof(UndoTip), nameof(RedoTip), nameof(HasSelection), nameof(CanCrossfade), nameof(HasClips) })
            OnPropertyChanged(p);
    }

    private void RaiseEditing()
    {
        _clipGain = Clip?.GainDb ?? 0;
        _fadeInMs = Clip is { } a ? a.FadeIn / Rate * 1000 : 0;
        _fadeOutMs = Clip is { } z ? z.FadeOut / Rate * 1000 : 0;
        foreach (var p in EditingProps) OnPropertyChanged(p);
    }

    private static readonly string[] EditingProps =
    [
        nameof(SelectedCount), nameof(HasClips), nameof(HasRange), nameof(RangeText), nameof(CanUndo), nameof(CanRedo), nameof(UndoTip), nameof(RedoTip),
        nameof(HasSelection), nameof(CanCrossfade), nameof(SelectionText), nameof(SilenceTargetText), nameof(GroupTargetText), nameof(CanUsePart), nameof(TakeTargetText), nameof(ClipGain), nameof(ClipGainValueText),
        nameof(FadeInMs), nameof(FadeOutMs), nameof(FadeInText), nameof(FadeOutText), nameof(FadeMaxMs), nameof(ClipMuted),
    ];

    // ---- Helpers ------------------------------------------------------------------------------------

    private void Op(string op, params (string Key, string Value)[] args)
    {
        var d = new Dictionary<string, string> { ["op"] = op };
        foreach (var (k, v) in args) d[k] = v;
        if (!LinksOn) d["linked"] = "0";
        Send("studio.op", d);
    }

    private static string S(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
    private static string Join(IEnumerable<string>? ids) => string.Join(',', ids ?? []);

    private static string Duration(double seconds) =>
        seconds >= 60 ? $"{(int)(seconds / 60)} min {seconds % 60:00} s" : $"{seconds:0.0} s";
}
