using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.Audio.Studio;

namespace NexAudio.App.ViewModels;

/// <summary>Studio, phase 5: recording takes in Studio (punch and loop), take lanes and the best take.</summary>
public sealed partial class StudioScreen
{
    /// <summary>A take's lane and row are named "k:" + track id + ":" + take id.</summary>
    public const string TakeLane = "k:";

    private (StudioTrack Track, StudioTake Take)? TakeOf(string? laneId)
    {
        if (laneId is not { } id || !id.StartsWith(TakeLane, StringComparison.Ordinal) || _session is not { } s) return null;
        var parts = id[TakeLane.Length..].Split(':', 2);
        if (parts.Length != 2 || s.Track(parts[0]) is not { } t || t.Takes.FirstOrDefault(k => k.Id == parts[1]) is not { } take) return null;
        return (t, take);
    }

    // ---- Recording takes ------------------------------------------------------------------------------

    /// <summary>Studio is recording takes (the desk's own recording is <see cref="IsRecording"/>).</summary>
    public bool IsTakeRecording => _st.Recording;
    public bool CanRecordTake => CanEdit && !IsTakeRecording && !IsRemote;

    /// <summary>Keep only the picked stretch (with a run-up before it).</summary>
    [ObservableProperty] private bool _takePunch;
    /// <summary>Go round the picked stretch, a take each time.</summary>
    [ObservableProperty] private bool _takeLoop;

    partial void OnTakePunchChanged(bool value)
    {
        if (value) TakeLoop = false;
        OnPropertyChanged(nameof(TakeTargetText));
    }

    partial void OnTakeLoopChanged(bool value)
    {
        if (value) TakePunch = false;
        OnPropertyChanged(nameof(TakeTargetText));
    }

    private List<StudioTrack> TakeTracks()
    {
        if (_session is not { } s) return [];
        var ids = GroupTracks();
        if (ids.Count == 0 && TakeOf(SelectedTrack) is { } k) ids = [k.Track.Id];
        return s.Tracks.Where(t => ids.Contains(t.Id) && t.Input > 0).ToList();
    }

    public string TakeTargetText
    {
        get
        {
            var tracks = TakeTracks();
            var onto = tracks.Count == 0 ? "Pick the track to record onto (click it, or Ctrl + click for more)."
                : "Records onto " + string.Join(", ", tracks.Take(4).Select(t => $"{t.Name} (ch {t.Input})")) + (tracks.Count > 4 ? $" and {tracks.Count - 4} more" : "") + ".";
            var how = (TakeLoop || TakePunch) && !HasRange ? " Pick a stretch first (Shift + drag) to punch or loop."
                : TakeLoop ? $" Goes round {Timeline.Clock(RangeFrom)} to {Timeline.Clock(RangeTo)}, a take each time, after a {StudioPlayer.RunUpSeconds:0} s run-up."
                : TakePunch ? $" Keeps only {Timeline.Clock(RangeFrom)} to {Timeline.Clock(RangeTo)}, after a {StudioPlayer.RunUpSeconds:0} s run-up."
                : " Starts at the playhead and keeps going until you stop.";
            return onto + how;
        }
    }

    [RelayCommand]
    private void RecordTake()
    {
        var tracks = TakeTracks();
        if (!CanRecordTake || tracks.Count == 0) return;
        var d = new Dictionary<string, string>
        {
            ["tracks"] = string.Join(',', tracks.Select(t => t.Id)),
            ["from"] = S(Playhead),
        };
        if ((TakeLoop || TakePunch) && HasRange)
        {
            d["in"] = S(RangeFrom);
            d["out"] = S(RangeTo);
            d[TakeLoop ? "loop" : "punch"] = "1";
        }
        Send("studio.record", d);
    }

    [RelayCommand] private void StopTake() => Send("studio.stop");

    public string TakeRecordingText
    {
        get
        {
            if (!IsTakeRecording || _session is not { } s) return "";
            var names = (_st.RecordingInputs ?? []).Select(n => s.Tracks.FirstOrDefault(t => t.Input == n)?.Name ?? $"Ch {n}");
            return "Recording a take onto " + string.Join(", ", names) + (_st.Pass > 0 ? $" · time round {_st.Pass}" : "");
        }
    }

    // ---- Take lanes -----------------------------------------------------------------------------------

    internal void ToggleTakes(StudioTrackRow row)
    {
        if (!CanEdit || _session?.Track(row.Id) is not { Takes.Count: > 0 } t) return;
        Op("takes.open", ("track", t.Id), ("value", t.TakesOpen ? "false" : "true"));
    }

    public bool HasTake => TakeOf(SelectedTrack) is not null && CanEdit;
    public string TakeTitle => TakeOf(SelectedTrack) is { } k ? $"{k.Take.Name} · {k.Track.Name}" : "";

    public string TakeSub => TakeOf(SelectedTrack) is { } k && k.Take.Clips.Count > 0
        ? k.Take.Name == StudioTakes.Original
            ? "What the track held before the first take."
            : $"{Timeline.Clock(k.Take.Clips.Min(c => c.Start) / Rate)} to {Timeline.Clock(k.Take.Clips.Max(c => c.End) / Rate)}"
        : "";

    /// <summary>A stretch is picked on this take's lane: its part can go into the best take.</summary>
    public bool CanUsePart => HasTake && HasRange && RangeTracks?.Contains(SelectedTrack!) == true;

    [RelayCommand]
    private void UseTake()
    {
        if (TakeOf(SelectedTrack) is { } k) Op("take.use", ("track", k.Track.Id), ("take", k.Take.Id));
    }

    [RelayCommand]
    private void UsePart()
    {
        if (!CanUsePart || TakeOf(SelectedTrack) is not { } k) return;
        Op("take.use", ("track", k.Track.Id), ("take", k.Take.Id), ("from", S(RangeFrom)), ("to", S(RangeTo)));
        ClearRange();
    }

    [RelayCommand]
    private void DeleteTake()
    {
        if (TakeOf(SelectedTrack) is { } k) Op("take.delete", ("track", k.Track.Id), ("take", k.Take.Id));
    }

    private void RaiseTakes()
    {
        foreach (var p in new[]
                 {
                     nameof(IsTakeRecording), nameof(CanRecordTake), nameof(TakeTargetText), nameof(TakeRecordingText), nameof(HasTake), nameof(TakeTitle),
                     nameof(TakeSub), nameof(CanUsePart),
                 })
            OnPropertyChanged(p);
    }
}
