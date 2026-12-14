using System.Globalization;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NexAudio.App.Controls;
using Nexora.Audio.Studio;

namespace NexAudio.App.ViewModels;

/// <summary>Studio, phase 7: volume and pan automation (drawn on the lanes, or written by riding the track's sliders while playing).</summary>
public sealed partial class StudioScreen
{
    /// <summary>The lane drawn over the clips: none, volume or pan.</summary>
    [ObservableProperty] private AutoLane _autoShown;

    /// <summary>While on and Studio plays, moving a track's Level or Pan slider writes the lane instead of the track's own setting.</summary>
    [ObservableProperty] private bool _writeAuto;

    public bool VolumeTool
    {
        get => AutoShown == AutoLane.Volume;
        set => AutoShown = value ? AutoLane.Volume : AutoShown == AutoLane.Volume ? AutoLane.None : AutoShown;
    }

    public bool PanTool
    {
        get => AutoShown == AutoLane.Pan;
        set => AutoShown = value ? AutoLane.Pan : AutoShown == AutoLane.Pan ? AutoLane.None : AutoShown;
    }

    partial void OnAutoShownChanged(AutoLane value)
    {
        // Drawing a lane and dragging clips or stretches are different tools.
        if (value != AutoLane.None && RangeTool) RangeTool = false;
        OnPropertyChanged(nameof(VolumeTool));
        OnPropertyChanged(nameof(PanTool));
        OnPropertyChanged(nameof(MoveTool));
        OnPropertyChanged(nameof(AutoHint));
        OnPropertyChanged(nameof(SelectionText));
    }

    partial void OnWriteAutoChanged(bool value)
    {
        OnPropertyChanged(nameof(AutoHint));
        OnPropertyChanged(nameof(SelectionText));
    }

    public string AutoHint => AutoShown switch
    {
        AutoLane.Volume => "Volume lanes: click to add a point, drag to move it, right-click (or Alt + click) to take it away.",
        AutoLane.Pan => "Pan lanes: click to add a point, drag to move it, right-click (or Alt + click) to take it away.",
        _ => WriteAuto ? "Write is on: while Studio plays, the picked track's Level and Pan sliders write its lanes." : "",
    };

    // Volume lanes run from −60 dB (bottom) to +12 dB (top) in even steps of dB; pan from left (bottom) to right (top).
    private static double VolumeToLane(double db) => Math.Clamp((db - StudioTrack.MinDb) / (StudioTrack.MaxDb - StudioTrack.MinDb), 0, 1);
    private static double LaneToVolume(double v) => StudioTrack.MinDb + Math.Clamp(v, 0, 1) * (StudioTrack.MaxDb - StudioTrack.MinDb);
    private static double PanToLane(double pan) => Math.Clamp((pan + 1) / 2, 0, 1);
    private static double LaneToPan(double v) => Math.Clamp(v, 0, 1) * 2 - 1;

    private static List<Point> LanePoints(List<AutoPoint> lane, double rate, Func<double, double> map) =>
        lane.Select(p => new Point(p.Frame / rate, map(p.Value))).ToList();

    /// <summary>The automation parts of a track's lane on the timeline.</summary>
    private static TimelineLane TrackLane(StudioTrack t, string id, Avalonia.Media.Color colour, bool dim, double rate) => new()
    {
        TrackId = id, Colour = colour, Dim = dim,
        Volume = LanePoints(t.Volume, rate, VolumeToLane), Pan = LanePoints(t.PanAuto, rate, PanToLane),
        VolumeRest = VolumeToLane(t.GainDb), PanRest = PanToLane(t.Pan), VolumeOn = t.VolumeOn, PanOn = t.PanOn,
    };

    private static TimelineLane FolderLaneOf(StudioFolder f, string id, Avalonia.Media.Color colour, bool dim, double rate) => new()
    {
        TrackId = id, Colour = colour, Dim = dim, Summary = true,
        Volume = LanePoints(f.Volume, rate, VolumeToLane), VolumeRest = VolumeToLane(f.GainDb), VolumeOn = f.VolumeOn,
    };

    /// <summary>Points drawn on a lane: sent as "seconds:value" in dB or pan.</summary>
    internal void AutoChanged(string laneId, AutoLane lane, IReadOnlyList<Point> points)
    {
        if (lane == AutoLane.None || _session is null) return;
        var pan = lane == AutoLane.Pan;
        var text = string.Join(',', points.OrderBy(p => p.X).Select(p =>
            S(Math.Max(0, p.X)) + ":" + (pan ? LaneToPan(p.Y) : LaneToVolume(p.Y)).ToString("0.###", CultureInfo.InvariantCulture)));
        var who = FolderOf(laneId) is { } f ? ("folder", f.Id) : ("track", laneId);
        if (who.Item1 == "folder" && pan) return;
        Op("auto.set", who, ("lane", pan ? "pan" : "volume"), ("points", text));
    }

    // ---- The track's and folder's lane switches in the side panel --------------------------------------

    public string TrackVolumeLaneText => Track is { } t ? LaneText(t.Volume.Count, t.VolumeOn) : "";
    public string TrackPanLaneText => Track is { } t ? LaneText(t.PanAuto.Count, t.PanOn) : "";
    public string FolderVolumeLaneText => Folder is { } f ? LaneText(f.Volume.Count, f.VolumeOn) : "";
    public bool TrackHasVolumeLane => Track is { Volume.Count: > 0 };
    public bool TrackHasPanLane => Track is { PanAuto.Count: > 0 };
    public bool FolderHasVolumeLane => Folder is { Volume.Count: > 0 };

    private static string LaneText(int points, bool on) =>
        points == 0 ? "No points yet" : $"{points} point{(points == 1 ? "" : "s")} · {(on ? "playing" : "off, the slider's setting plays")}";

    public bool TrackVolumeOn
    {
        get => Track?.VolumeOn ?? true;
        set
        {
            if (Track is { } t && t.VolumeOn != value) Op("auto.on", ("track", t.Id), ("lane", "volume"), ("value", value ? "true" : "false"));
        }
    }

    public bool TrackPanOn
    {
        get => Track?.PanOn ?? true;
        set
        {
            if (Track is { } t && t.PanOn != value) Op("auto.on", ("track", t.Id), ("lane", "pan"), ("value", value ? "true" : "false"));
        }
    }

    public bool FolderVolumeOn
    {
        get => Folder?.VolumeOn ?? true;
        set
        {
            if (Folder is { } f && f.VolumeOn != value) Op("auto.on", ("folder", f.Id), ("lane", "volume"), ("value", value ? "true" : "false"));
        }
    }

    [RelayCommand]
    private void ClearVolumeLane()
    {
        if (Track is { } t) Op("auto.clear", ("track", t.Id), ("lane", "volume"));
        else if (Folder is { } f) Op("auto.clear", ("folder", f.Id), ("lane", "volume"));
    }

    [RelayCommand]
    private void ClearPanLane()
    {
        if (Track is { } t) Op("auto.clear", ("track", t.Id), ("lane", "pan"));
    }

    [RelayCommand] private void ShowVolume() => AutoShown = AutoShown == AutoLane.Volume ? AutoLane.None : AutoLane.Volume;
    [RelayCommand] private void ShowPan() => AutoShown = AutoShown == AutoLane.Pan ? AutoLane.None : AutoLane.Pan;

    /// <summary>The track's slider moved: with Write on and Studio playing, it writes the lane.</summary>
    private bool Writing => WriteAuto && IsPlaying;

    private void RaiseAuto()
    {
        foreach (var p in new[]
                 {
                     nameof(TrackVolumeLaneText), nameof(TrackPanLaneText), nameof(FolderVolumeLaneText), nameof(TrackHasVolumeLane),
                     nameof(TrackHasPanLane), nameof(FolderHasVolumeLane), nameof(TrackVolumeOn), nameof(TrackPanOn), nameof(FolderVolumeOn),
                 })
            OnPropertyChanged(p);
    }
}
