using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.App.Services;
using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.App.ViewModels;

/// <summary>
/// Breakers on the Live Output page: a strip of buttons under Live (click to cover the screen until the next send),
/// and a Breakers tab to add, name and set them up, and to choose a screen's transition.
/// </summary>
public sealed partial class LiveOutputViewModel
{
    public ObservableCollection<BreakerRow> BreakerRows { get; } = [];
    public ObservableCollection<string> StingerChoices { get; } = [];

    public static IReadOnlyList<string> BreakerEnds { get; } = Enum.GetValues<BreakerEnd>().Select(BreakerInfo.EndText).ToList();
    public static IReadOnlyList<IBrush> BreakerColourBrushes { get; } = BreakerInfo.Colours.Select(c => (IBrush)new SolidColorBrush(Color.Parse(c))).ToList();

    public bool HasBreakers => BreakerRows.Count > 0;
    public bool NoBreakers => BreakerRows.Count == 0;
    public bool TabBreakers => ExtrasTab == 8;

    [ObservableProperty] private string _breakerNow = "No breaker on this screen.";
    [ObservableProperty] private bool _breakerIsUp;
    [ObservableProperty] private string _breakerStatus = "";
    [ObservableProperty] private bool _addingBreaker;

    private List<BreakerInfo> _stingerOptions = [];
    private bool _syncingStinger;
    [ObservableProperty] private int _stingerIndex;

    private void LoadBreakers()
    {
        var library = Live.Breakers;
        if (BreakerRows.Select(r => r.Info).SequenceEqual(library) && BreakerRows.All(r => r.Media == BinFile(r.Info.File))) { SyncBreakers(); return; }
        BreakerRows.Clear();
        foreach (var b in library) BreakerRows.Add(new BreakerRow(b, BinFile(b.File)));
        _stingerOptions = library.Where(b => BinFile(b.File)?.AlphaFile is not null).ToList();
        _syncingStinger = true;
        StingerChoices.Clear();
        StingerChoices.Add("None: a normal fade");
        foreach (var b in _stingerOptions) StingerChoices.Add(b.Name);
        _syncingStinger = false;
        OnPropertyChanged(nameof(HasBreakers));
        OnPropertyChanged(nameof(NoBreakers));
        SyncBreakers();
    }

    private MediaInfo? BinFile(string file) => (Live.Library?.MediaBin ?? []).FirstOrDefault(m => m.File == file);

    /// <summary>Which breaker is up on the screen being worked on, and its transition.</summary>
    private void SyncBreakers()
    {
        if (BreakerRows.Count != Live.Breakers.Count) { LoadBreakers(); return; }
        var frame = SelectedScreen is { } s ? Live.Snapshot.FrameFor(s.Id) : null;
        var up = frame?.Breaker;
        foreach (var r in BreakerRows) r.IsOn = up?.Breaker.Id == r.Info.Id;
        BreakerIsUp = up is not null;
        BreakerNow = SelectedScreen?.Kind == ScreenKind.Stage
            ? "Breakers do not go on the Stage Monitor."
            : up is null ? "No breaker on this screen." : $"{up.Breaker.Name} is up. It comes down when you send the next thing here.";
        _syncingStinger = true;
        var st = frame?.Stinger?.Breaker.Id;
        StingerIndex = st is null ? 0 : _stingerOptions.FindIndex(b => b.Id == st) + 1;
        _syncingStinger = false;
    }

    partial void OnStingerIndexChanged(int value)
    {
        if (_syncingStinger || Live.Client is not { } c || value < 0) return;
        var id = value == 0 || value > _stingerOptions.Count ? null : _stingerOptions[value - 1].Id;
        foreach (var t in Targets.Where(t => t.Kind != ScreenKind.Stage)) _ = c.SendAsync(new StingerCommand(t.Id, id));
    }

    /// <summary>Click a breaker: it covers the screen(s) until the next send. Click the one that is up to take it down.</summary>
    [RelayCommand]
    private async Task ToggleBreaker(BreakerRow row)
    {
        if (Live.Client is not { } c) return;
        if (row.Missing) { Live.RaiseToast($"{row.Name}: its video is no longer in the media bin.", true); return; }
        var screens = Targets.Where(t => t.Kind != ScreenKind.Stage).ToList();
        if (screens.Count == 0) { Live.RaiseToast("Breakers go on the audience screens and the Broadcast, not the Stage Monitor.", true); return; }
        var on = !row.IsOn;
        foreach (var t in screens) await c.SendAsync(new BreakerCommand(t.Id, on ? row.Info.Id : null));
    }

    [RelayCommand]
    private async Task BreakerOff()
    {
        if (Live.Client is not { } c) return;
        foreach (var t in Targets.Where(t => t.Kind != ScreenKind.Stage)) await c.SendAsync(new BreakerCommand(t.Id, null));
    }

    // ---------- Adding and editing ----------

    [ObservableProperty] private BreakerInfo? _editingBreaker;
    [ObservableProperty] private string _breakerName = "";
    [ObservableProperty] private int _breakerColourIndex;
    [ObservableProperty] private int _breakerEndIndex;
    [ObservableProperty] private double _breakerLoopFrom;
    [ObservableProperty] private bool _breakerSound = true;
    [ObservableProperty] private double _breakerVolume = 100;
    [ObservableProperty] private string _breakerOutput = MediaSectionViewModel.DefaultOutput;
    [ObservableProperty] private double _breakerFadeIn = 300;
    [ObservableProperty] private double _breakerFadeOut = 400;
    [ObservableProperty] private double _breakerCoverAt;
    [ObservableProperty] private string? _breakerProblem;

    public bool IsEditingBreaker => EditingBreaker is not null;
    public bool BreakerLoopsPart => BreakerEndIndex == (int)BreakerEnd.IntroThenLoop;
    public bool EditingSeeThrough => EditingBreaker is { } b && BinFile(b.File)?.AlphaFile is not null;
    public string EditingVideoText => EditingBreaker is { } b && BinFile(b.File) is { } m
        ? $"{m.Title} · {TimeText(m.DurationSeconds)}{(m.AlphaFile is not null ? " · see-through" : "")}"
        : "The video is missing from the media bin.";
    public IReadOnlyList<string> BreakerOutputs => [MediaSectionViewModel.DefaultOutput, .. Live.Engine.MediaOutputs ?? []];

    partial void OnEditingBreakerChanged(BreakerInfo? value)
    {
        OnPropertyChanged(nameof(IsEditingBreaker));
        OnPropertyChanged(nameof(EditingSeeThrough));
        OnPropertyChanged(nameof(EditingVideoText));
        OnPropertyChanged(nameof(BreakerOutputs));
    }

    partial void OnBreakerEndIndexChanged(int value) => OnPropertyChanged(nameof(BreakerLoopsPart));

    private static string TimeText(double seconds) => seconds <= 0 ? "length unknown" : TimeSpan.FromSeconds(seconds).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss");

    /// <summary>Copies the videos to the Live Output PC (into a Breakers folder of the media bin) and makes a breaker of each.</summary>
    public async Task AddBreakersAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0 || Live.Client is not { } c) return;
        var videos = paths.Where(p => Nexora.Server.LiveServer.MediaKindOf(p) == MediaKind.Video).ToList();
        if (videos.Count < paths.Count) Live.RaiseToast($"{paths.Count - videos.Count} file(s) skipped: a breaker is a video.", true);
        if (videos.Count == 0) return;
        AddingBreaker = true;
        var added = new List<BreakerInfo>();
        try
        {
            var n = 0;
            foreach (var p in videos)
            {
                n++;
                var name = Path.GetFileName(p);
                BreakerStatus = videos.Count == 1 ? $"Copying {name}…" : $"Copying {n} of {videos.Count}: {name}…";
                try
                {
                    var progress = new Progress<double>(v =>
                    {
                        if (v >= 0.999) BreakerStatus = $"Checking {name} (a see-through video takes a little longer)…";
                    });
                    var info = await c.AddMediaAsync(p, "Breakers", progress);
                    if (info.Kind != MediaKind.Video) continue;
                    added.Add(new BreakerInfo("", info.Title, info.File, BreakerInfo.Colours[(Live.Breakers.Count + added.Count) % BreakerInfo.Colours.Count]));
                    if (info.Problem is { } problem) Live.RaiseToast($"{info.Title}: {problem}", true);
                }
                catch (Exception ex) { Live.RaiseToast($"Could not add {name}: {ex.Message}", true); }
            }
            if (added.Count > 0) await c.SendAsync(new SaveBreakers([.. Live.Breakers, .. added]));
            BreakerStatus = added.Count switch
            {
                0 => "",
                1 => $"Added {added[0].Name}. Click it under Live to put it up.",
                _ => $"Added {added.Count} breakers.",
            };
        }
        finally { AddingBreaker = false; }
    }

    [RelayCommand]
    private void EditBreaker(BreakerRow row)
    {
        var b = row.Info;
        EditingBreaker = b;
        BreakerName = b.Name;
        BreakerColourIndex = Math.Max(0, BreakerInfo.Colours.ToList().IndexOf(b.Colour));
        BreakerEndIndex = (int)b.End;
        BreakerLoopFrom = b.LoopFrom;
        BreakerSound = b.Sound;
        BreakerVolume = b.Volume;
        BreakerOutput = b.AudioDevice ?? MediaSectionViewModel.DefaultOutput;
        BreakerFadeIn = b.FadeInMs;
        BreakerFadeOut = b.FadeOutMs;
        BreakerCoverAt = b.CoverAt;
        BreakerProblem = row.Missing ? "This breaker's video is no longer in the media bin. Delete it and add the video again." : null;
    }

    [RelayCommand]
    private async Task SaveBreaker()
    {
        if (EditingBreaker is not { } editing || Live.Client is not { } c) return;
        var duration = BinFile(editing.File)?.DurationSeconds ?? 0;
        var end = (BreakerEnd)Math.Clamp(BreakerEndIndex, 0, BreakerEnds.Count - 1);
        if (end == BreakerEnd.IntroThenLoop && duration > 0 && BreakerLoopFrom >= duration - 0.3)
        {
            BreakerProblem = $"The loop has to start before the end ({TimeText(duration)}).";
            return;
        }
        var b = editing with
        {
            Name = BreakerName.Trim().Length > 0 ? BreakerName.Trim() : editing.Name,
            Colour = BreakerInfo.Colours[Math.Clamp(BreakerColourIndex, 0, BreakerInfo.Colours.Count - 1)],
            End = end,
            LoopFrom = Math.Round(BreakerLoopFrom, 2),
            Sound = BreakerSound,
            Volume = (int)Math.Round(BreakerVolume),
            AudioDevice = BreakerOutput == MediaSectionViewModel.DefaultOutput ? null : BreakerOutput,
            FadeInMs = (int)Math.Round(BreakerFadeIn),
            FadeOutMs = (int)Math.Round(BreakerFadeOut),
            CoverAt = Math.Round(BreakerCoverAt, 2),
        };
        var list = Live.Breakers.Select(x => x.Id == b.Id ? b : x).ToList();
        await c.SendAsync(new SaveBreakers(list));
        EditingBreaker = null;
    }

    [RelayCommand]
    private async Task DeleteBreaker()
    {
        if (EditingBreaker is not { } editing || Live.Client is not { } c) return;
        await c.SendAsync(new SaveBreakers(Live.Breakers.Where(b => b.Id != editing.Id).ToList()));
        EditingBreaker = null;
    }

    [RelayCommand] private void CancelBreaker() => EditingBreaker = null;

    [RelayCommand]
    private async Task MoveBreakerUp(BreakerRow row)
    {
        if (Live.Client is not { } c) return;
        var list = Live.Breakers.ToList();
        var i = list.FindIndex(b => b.Id == row.Info.Id);
        if (i <= 0) return;
        (list[i - 1], list[i]) = (list[i], list[i - 1]);
        await c.SendAsync(new SaveBreakers(list));
    }
}

/// <summary>One breaker: a coloured button under Live, and a row in the Breakers tab.</summary>
public sealed partial class BreakerRow : ObservableObject
{
    public BreakerRow(BreakerInfo info, MediaInfo? media)
    {
        Info = info;
        Media = media;
        try { Colour = new SolidColorBrush(Color.Parse(info.Colour)); }
        catch (FormatException) { Colour = new SolidColorBrush(Color.Parse(BreakerInfo.DefaultColour)); }
        if (media?.Thumbnail is { } th) _ = LoadThumbAsync(th);
    }

    public BreakerInfo Info { get; }
    public MediaInfo? Media { get; }
    public string Name => Info.Name;
    public IBrush Colour { get; }
    public bool Missing => Media is null;
    public bool SeeThrough => Media?.AlphaFile is not null;

    public string Detail => Media is null
        ? "Video missing from the media bin"
        : string.Join(" · ", new[]
        {
            Info.End switch { BreakerEnd.Loop => "Loops", BreakerEnd.Hold => "Holds the last picture", _ => $"Loops from {Info.LoopFrom:0.#} s" },
            SeeThrough ? "see-through" : null,
            Info.Sound ? null : "silent",
        }.Where(x => x is not null));

    [ObservableProperty] private bool _isOn;
    [ObservableProperty] private Avalonia.Media.Imaging.Bitmap? _thumb;

    private async Task LoadThumbAsync(string file)
    {
        try
        {
            if (await MediaThumbs.EnsureAsync(file) is not { } path) return;
            await using var fs = File.OpenRead(path);
            var bmp = Avalonia.Media.Imaging.Bitmap.DecodeToWidth(fs, 160);
            Avalonia.Threading.Dispatcher.UIThread.Post(() => Thumb = bmp);
        }
        catch (Exception) { }
    }
}
