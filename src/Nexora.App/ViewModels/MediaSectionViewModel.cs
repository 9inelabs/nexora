using System.Collections.ObjectModel;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.App.Controls;
using Nexora.App.Services;
using Nexora.Core.Config;
using Nexora.Core.Live;
using Nexora.Core.Model;
using Nexora.Core.Protocol;
using Nexora.Server;

namespace Nexora.App.ViewModels;

/// <summary>
/// Media &amp; Playback: the media bin (folders, search, thumbnails), today's playlist, and the player.
/// Files live on the Live Output PC (copied there when added). Picking a file opens it there straight away,
/// paused on its first frame, so Play is instant. Sound plays from the Live Output PC, once.
/// </summary>
public sealed partial class MediaSectionViewModel : SectionBase, IKeyHandler, IServiceItemTarget
{
    public const string AllFolders = "All media";
    public const string DefaultOutput = "Default sound output";

    private readonly DispatcherTimer _tick;
    private readonly DispatcherTimer _preload;
    private bool _syncing;
    private bool _scrubbing;
    private string? _lastPlayed;
    private bool _lastWasEnding;

    public MediaSectionViewModel() : base(SectionKind.Media)
    {
        _tick = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Tick());
        _tick.Start();
        _preload = new DispatcherTimer(TimeSpan.FromMilliseconds(120), DispatcherPriority.Background, (_, _) => SendPreload());
        LoadBin();
        SyncNowPlaying(fromServer: true);
        SelectedFolder = AllFolders;
    }

    public static IReadOnlyList<int> FadeChoices { get; } = [0, 250, 500, 1000, 1500, 2000, 3000];

    public ObservableCollection<MediaBinItem> Items { get; } = [];
    public ObservableCollection<MediaBinItem> Shown { get; } = [];
    public ObservableCollection<MediaBinItem> Playlist { get; } = [];
    public ObservableCollection<string> Folders { get; } = [AllFolders];
    public ObservableCollection<string> Outputs { get; } = [DefaultOutput];

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string? _selectedFolder;
    [ObservableProperty] private MediaBinItem? _picked;
    [ObservableProperty] private bool _toAudience = true;
    [ObservableProperty] private bool _toStage;
    [ObservableProperty] private bool _loop;
    [ObservableProperty] private bool _muted;
    [ObservableProperty] private int _volume = 100;
    [ObservableProperty] private int _fadeInMs = 500;
    [ObservableProperty] private int _fadeOutMs = 500;
    [ObservableProperty] private string _output = DefaultOutput;
    [ObservableProperty] private bool _showTextOver;
    [ObservableProperty] private bool _autoNext = true;
    [ObservableProperty] private double _scrub;
    [ObservableProperty] private bool _adding;
    [ObservableProperty] private double _addProgress;
    [ObservableProperty] private string _addStatus = "";
    [ObservableProperty] private string _pickedFolder = "";
    [ObservableProperty] private string _pickedTitle = "";

    // ---------- What is playing (the Live Output PC's media layer) ----------

    private MediaPlay? NowPlaying =>
        Live.Snapshot.Sources.FirstOrDefault(s => s.Key == Sections.SourceKey(LiveState.LiveOutputPc, SectionKind.Media))?.Current?.Media;

    public bool MediaOn => NowPlaying is not null;
    public bool MediaPlaying => NowPlaying?.Playing == true;
    public bool MediaPaused => NowPlaying is { Playing: false };
    public string NowTitle => NowPlaying?.Media.Title ?? "Nothing on the screens";
    public string NowState => NowPlaying switch
    {
        null => "Pick something, then Play. It starts at once.",
        { Media.Kind: MediaKind.Image } p => "Picture on " + Where(p),
        { Media.IsStream: true, Playing: true } p => $"Live stream on {Where(p)} · {StreamStateOf(p.Media.File) ?? "starting"}",
        { Media.IsStream: true } p => $"Live stream paused on {Where(p)}",
        { Playing: true, Loop: true } p => $"Looping on {Where(p)} · {Time(p.Position(DateTime.UtcNow))}",
        { Playing: true } p => $"Playing on {Where(p)} · {Time(p.Position(DateTime.UtcNow))} of {Time(p.Media.DurationSeconds)}",
        { } p => $"Paused at {Time(p.PausedAt)} · on {Where(p)}",
    };
    public string NowLeft => NowPlaying is { Loop: false } p && p.Media.Kind != MediaKind.Image && p.Media.DurationSeconds > 0
        ? "-" + Time(p.Left(DateTime.UtcNow)) : "";
    public bool NowLow => NowPlaying is { Playing: true, Loop: false } p && p.Media.Kind != MediaKind.Image && p.Media.DurationSeconds > 0 && p.Left(DateTime.UtcNow) <= 10;
    public double NowDuration => Math.Max(0.1, NowPlaying?.Media.DurationSeconds ?? 0.1);
    public bool CanScrub => NowPlaying is { Media.Kind: not MediaKind.Image, Media.DurationSeconds: > 0 };
    public string ScrubText => Time(Scrub);

    /// <summary>The picked file is open and ready on the Live Output PC.</summary>
    public bool PickedReady => Picked is { } p && (p.Info.Kind == MediaKind.Image || Live.Engine.MediaReady == p.Info.File
        || (NowPlaying?.Media.File == p.Info.File && (!p.Info.IsStream || Live.Engine.LiveStream is { Ok: true })));
    public string ReadyText => Picked is null ? "" : Picked.Info.IsStream
        ? (StreamStateOf(Picked.Info.File) is { } st ? (PickedReady ? "Ready · " + st : st) : "Connecting…")
        : PickedReady ? "Ready: starts at once" : "Getting it ready…";

    /// <summary>What the Live Output PC says about this stream ("Live · 720p", "Reading the link…"), if it has it open.</summary>
    private string? StreamStateOf(string file) => Live.Engine.LiveStream is { } s && s.File == file ? s.State : null;

    public bool HasItems => Items.Count > 0;
    public bool NoItems => Items.Count == 0;
    public bool HasPlaylist => Playlist.Count > 0;
    public bool HasPicked => Picked is not null;
    public bool NoTargets => !ToAudience && !ToStage;
    public bool MayAdd => MayEdit && Live.IsConnected;
    public string CountText => Shown.Count == Items.Count ? $"{Items.Count} items" : $"{Shown.Count} of {Items.Count} items";

    private static string Where(MediaPlay p) => (p.Audience, p.Stage) switch
    {
        (true, true) => "audience and stage",
        (false, true) => "the stage",
        _ => "the audience screens",
    };

    private static string Time(double s)
    {
        if (s < 0 || double.IsNaN(s)) s = 0;
        var t = TimeSpan.FromSeconds(Math.Round(s));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    // ---------- The bin ----------

    protected override void OnLive(string? property)
    {
        if (property == nameof(Live.Library)) LoadBin();
        if (property == nameof(Live.Snapshot)) SyncNowPlaying(fromServer: true);
        if (property == nameof(Live.Engine))
        {
            RefreshOutputs();
            OnPropertyChanged(nameof(PickedReady));
            OnPropertyChanged(nameof(ReadyText));
            OnPropertyChanged(nameof(LinkReaderText));
            OnPropertyChanged(nameof(StreamProblem));
            OnPropertyChanged(nameof(HasStreamProblem));
        }
        if (property == nameof(Live.IsConnected)) OnPropertyChanged(nameof(MayAdd));
    }

    private void LoadBin()
    {
        var bin = Live.Library?.MediaBin ?? [];
        var byFile = Items.ToDictionary(i => i.Info.File);
        Items.Clear();
        foreach (var m in bin)
        {
            if (byFile.TryGetValue(m.File, out var old) && old.Info == m) Items.Add(old);
            else Items.Add(new MediaBinItem(m));
        }
        Playlist.Clear();
        foreach (var f in Live.Library?.MediaPlaylist ?? [])
            if (Items.FirstOrDefault(i => i.Info.File == f) is { } it) Playlist.Add(it);
        var folders = Items.Select(i => i.Info.Folder).Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f!).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f).ToList();
        foreach (var f in Folders.Skip(1).Where(f => !folders.Contains(f)).ToList()) if (f != SelectedFolder) Folders.Remove(f);
        foreach (var f in folders) if (!Folders.Contains(f)) Folders.Add(f);
        if (Picked is { } p) Picked = Items.FirstOrDefault(i => i.Info.File == p.Info.File);
        if (_pickWhenArrives is { } before && Items.FirstOrDefault(i => i.Info.IsStream && !before.Contains(i.Info.File)) is { } added)
        {
            _pickWhenArrives = null;
            Picked = added;
        }
        Filter();
        MarkOn();
        foreach (var i in Items) i.InPlaylist = Playlist.Contains(i);
        foreach (var n in new[] { nameof(HasItems), nameof(NoItems), nameof(HasPlaylist) }) OnPropertyChanged(n);
    }

    partial void OnSearchChanged(string value) => Filter();
    partial void OnSelectedFolderChanged(string? value) => Filter();

    private void Filter()
    {
        var words = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var folder = SelectedFolder is null or AllFolders ? null : SelectedFolder;
        var list = Items.Where(i => (folder is null || string.Equals(i.Info.Folder, folder, StringComparison.OrdinalIgnoreCase))
            && words.All(w => i.Info.Title.Contains(w, StringComparison.OrdinalIgnoreCase) || (i.Info.Folder ?? "").Contains(w, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        Shown.Clear();
        foreach (var i in list) Shown.Add(i);
        OnPropertyChanged(nameof(CountText));
    }

    private void MarkOn()
    {
        var on = NowPlaying?.Media.File;
        foreach (var i in Items) i.IsOn = i.Info.File == on;
    }

    // ---------- Picking ----------

    [RelayCommand]
    private void Pick(MediaBinItem item) => Picked = item;

    partial void OnPickedChanged(MediaBinItem? value)
    {
        foreach (var i in Items) i.IsPicked = i == value;
        PickedTitle = value?.Info.Title ?? "";
        PickedFolder = value?.Info.Folder ?? "";
        LoadAdjust();
        OnPropertyChanged(nameof(HasPicked));
        OnPropertyChanged(nameof(PickedIsStream));
        OnPropertyChanged(nameof(PickedLink));
        OnPropertyChanged(nameof(StreamProblem));
        OnPropertyChanged(nameof(HasStreamProblem));
        _lastStill = default;
        OnPropertyChanged(nameof(PickedReady));
        OnPropertyChanged(nameof(ReadyText));
        // Open it on the Live Output PC now (after a short pause, so arrowing through the list does not open every file).
        _preload.Stop();
        _preload.Start();
    }

    private string? _preloadSent;

    private void SendPreload()
    {
        _preload.Stop();
        var file = Picked?.Info.File;
        if (file == _preloadSent || IsTrainee || Live.Client is not { } c) return;
        _preloadSent = file;
        _ = c.SendAsync(new MediaPreload(file));
    }

    // ---------- Playing ----------

    private MediaPlay Build(MediaInfo m, bool playing, double at, long? id = null) => new(
        m, playing, DateTime.UtcNow, at, Loop, FadeInMs, FadeOutMs, Volume,
        Output == DefaultOutput ? null : Output, ShowTextOver, id ?? DateTime.UtcNow.Ticks, ToAudience, ToStage, Muted);

    private Task SendMedia(MediaPlay? p)
    {
        Showing = p is not null;
        if (IsTrainee)
        {
            Live.RaiseToast("Trainees can prepare, but nothing reaches the screens.");
            return Task.CompletedTask;
        }
        return Live.Client is { } c ? c.SendAsync(new MediaCommand(p)) : Task.CompletedTask;
    }

    /// <summary>Plays the picked file. If it is already up and paused, it carries on from there.</summary>
    [RelayCommand]
    private Task Play()
    {
        if (NoTargets)
        {
            Live.RaiseToast("Choose Audience, Stage or both first.", true);
            return Task.CompletedTask;
        }
        var now = NowPlaying;
        if (Picked is not { } m)
            return now is { Playing: false } ? SendMedia(now with { Playing = true }) : Task.CompletedTask;
        _lastPlayed = m.Info.File;
        if (now is { Playing: false } && now.Media.File == m.Info.File)
            return SendMedia(Build(m.Info, true, now.PausedAt, now.Id));
        return SendMedia(Build(m.Info, true, 0));
    }

    /// <summary>Puts the picked file up paused on its first frame (a picture simply shows).</summary>
    [RelayCommand]
    private Task Cue()
    {
        if (Picked is not { } m || NoTargets) return Task.CompletedTask;
        return SendMedia(Build(m.Info, m.Info.Kind == MediaKind.Image, 0));
    }

    [RelayCommand]
    private Task PlayPause()
    {
        if (NowPlaying is { Playing: true } p) return Pause();
        if (NowPlaying is { Playing: false } q && (Picked is null || Picked.Info.File == q.Media.File)) return SendMedia(q with { Playing = true });
        return Play();
    }

    [RelayCommand]
    private Task Pause()
    {
        if (NowPlaying is not { Playing: true } p || p.Media.Kind == MediaKind.Image) return Task.CompletedTask;
        return SendMedia(p with { Playing = false, PausedAt = p.Position(DateTime.UtcNow) });
    }

    [RelayCommand]
    private Task Restart()
    {
        if (NowPlaying is not { } p) return Task.CompletedTask;
        return SendMedia(p with { Playing = true, PausedAt = 0, Id = DateTime.UtcNow.Ticks });
    }

    [RelayCommand]
    private Task StopMedia()
    {
        _lastPlayed = null;
        return SendMedia(null);
    }

    /// <summary>The next file in today's playlist after the one playing (or the first).</summary>
    [RelayCommand]
    private Task PlayNext()
    {
        if (NextInPlaylist() is not { } next) return Task.CompletedTask;
        Picked = next;
        return Play();
    }

    private MediaBinItem? NextInPlaylist()
    {
        if (Playlist.Count == 0) return null;
        var on = NowPlaying?.Media.File ?? _lastPlayed;
        var at = Playlist.ToList().FindIndex(i => i.Info.File == on);
        return at < 0 ? Playlist[0] : at + 1 < Playlist.Count ? Playlist[at + 1] : null;
    }

    public string NextText => NextInPlaylist() is { } n ? "Next: " + n.Info.Title : HasPlaylist ? "End of the playlist" : "Add files to the playlist to play them in order";

    // Settings that reach a playing file straight away.
    partial void OnVolumeChanged(int value) => Adjust();
    partial void OnLoopChanged(bool value) => Adjust();
    partial void OnMutedChanged(bool value) => Adjust();
    partial void OnShowTextOverChanged(bool value) => Adjust();
    partial void OnOutputChanged(string value) => Adjust();
    partial void OnToAudienceChanged(bool value) { Adjust(); OnPropertyChanged(nameof(NoTargets)); }
    partial void OnToStageChanged(bool value) { Adjust(); OnPropertyChanged(nameof(NoTargets)); }

    private void Adjust()
    {
        if (_syncing || NowPlaying is not { } p) return;
        if (!ToAudience && !ToStage) return;
        _ = SendMedia(p with
        {
            Volume = Volume, Loop = Loop, Muted = Muted, ShowText = ShowTextOver, FadeOutMs = FadeOutMs,
            AudioDevice = Output == DefaultOutput ? null : Output, Audience = ToAudience, Stage = ToStage,
            PausedAt = p.Position(DateTime.UtcNow),
        });
    }

    // ---------- Scrub ----------

    public void BeginScrub() => _scrubbing = true;

    /// <summary>The scrub bar was let go: move the playing file there.</summary>
    public void EndScrub()
    {
        _scrubbing = false;
        if (NowPlaying is not { } p || !CanScrub) return;
        var to = Math.Clamp(Scrub, 0, p.Media.DurationSeconds);
        _ = SendMedia(p with { PausedAt = to, Id = DateTime.UtcNow.Ticks });
    }

    partial void OnScrubChanged(double value) => OnPropertyChanged(nameof(ScrubText));

    [RelayCommand]
    private Task Jump(string seconds)
    {
        if (NowPlaying is not { } p || !CanScrub) return Task.CompletedTask;
        var to = Math.Clamp(p.Position(DateTime.UtcNow) + double.Parse(seconds, System.Globalization.CultureInfo.InvariantCulture), 0, p.Media.DurationSeconds);
        return SendMedia(p with { PausedAt = to, Id = DateTime.UtcNow.Ticks });
    }

    // ---------- Keeping up ----------

    private void Tick()
    {
        RefreshStill();
        var p = NowPlaying;
        if (p is not null && !_scrubbing) Scrub = p.Position(DateTime.UtcNow);
        foreach (var n in new[] { nameof(NowState), nameof(NowLeft), nameof(NowLow) }) OnPropertyChanged(n);

        // Play next: the file that just ended was in the playlist and nobody stopped it.
        var ending = p is { Playing: true, Loop: false } && p.Media.Kind != MediaKind.Image && p.Media.DurationSeconds > 0 && p.Left(DateTime.UtcNow) <= 0.4;
        if (p is not null) _lastWasEnding = ending;
        else if (_lastWasEnding && AutoNext && _lastPlayed is not null && Playlist.Any(i => i.Info.File == _lastPlayed))
        {
            _lastWasEnding = false;
            if (NextInPlaylist() is { } next)
            {
                Picked = next;
                _ = Play();
            }
        }
    }

    private void SyncNowPlaying(bool fromServer)
    {
        var p = NowPlaying;
        if (p is not null && fromServer)
        {
            _syncing = true;
            Volume = p.Volume;
            Loop = p.Loop;
            Muted = p.Muted;
            ShowTextOver = p.ShowText;
            ToAudience = p.Audience;
            ToStage = p.Stage;
            if (p.AudioDevice is { } d && Outputs.Contains(d)) Output = d;
            _syncing = false;
            _lastPlayed = p.Media.File;
        }
        MarkOn();
        foreach (var n in new[]
        {
            nameof(MediaOn), nameof(MediaPlaying), nameof(MediaPaused), nameof(NowTitle), nameof(NowState), nameof(NowLeft), nameof(NowLow),
            nameof(NowDuration), nameof(CanScrub), nameof(NextText), nameof(PickedReady), nameof(ReadyText),
        }) OnPropertyChanged(n);
    }

    private void RefreshOutputs()
    {
        var outs = Live.Engine.MediaOutputs ?? [];
        foreach (var o in outs) if (!Outputs.Contains(o)) Outputs.Add(o);
    }

    // ---------- Adding files ----------

    /// <summary>Copies files to the Live Output PC, into the folder being looked at (or the one given).</summary>
    public async Task AddFilesAsync(IReadOnlyList<string> paths, string? folder = null)
    {
        if (!MayAdd || Live.Client is not { } c || paths.Count == 0) return;
        folder ??= SelectedFolder is null or AllFolders ? null : SelectedFolder;
        var supported = paths.Where(p => LiveServer.MediaKindOf(p) is not null).ToList();
        if (supported.Count < paths.Count)
            Live.RaiseToast($"{paths.Count - supported.Count} file(s) skipped: not a video, picture or sound file NEXORA plays.", true);
        if (supported.Count == 0) return;
        Adding = true;
        try
        {
            var n = 0;
            MediaInfo? last = null;
            foreach (var path in supported)
            {
                n++;
                var name = Path.GetFileName(path);
                AddStatus = supported.Count == 1 ? $"Copying {name} to the Live Output PC…" : $"Copying {n} of {supported.Count}: {name}…";
                AddProgress = 0;
                try
                {
                    var progress = new Progress<double>(v =>
                    {
                        AddProgress = v * 100;
                        if (v >= 0.999) AddStatus = $"Checking {name}…";
                    });
                    last = await c.AddMediaAsync(path, folder, progress);
                    // This PC has the file already: keep a copy for its previews, so nothing has to come back.
                    if (!S.IsLiveOutputPc && last.Thumbnail == last.File) TryCopy(path, last.File);
                }
                catch (Exception ex)
                {
                    Live.RaiseToast($"Could not add {name}: {ex.Message}", true);
                }
            }
            AddStatus = "";
            if (last is not null)
                Dispatcher.UIThread.Post(() =>
                {
                    if (Items.FirstOrDefault(i => i.Info.File == last.File) is { } it) Picked = it;
                }, DispatcherPriority.Background);
        }
        finally
        {
            Adding = false;
            AddProgress = 0;
        }
    }

    /// <summary>Media files are added as they are; PowerPoint and PDF files become one picture per slide, in a folder of their own.</summary>
    public async Task AddAnyAsync(IReadOnlyList<string> paths)
    {
        var decks = paths.Where(SlideImport.Handles).ToList();
        var plain = paths.Except(decks).ToList();
        if (plain.Count > 0) await AddFilesAsync(plain);
        foreach (var deck in decks) await ImportSlidesAsync(deck);
    }

    /// <summary>
    /// A PowerPoint or PDF becomes pictures in a folder named after it. While one of them is showing, the arrow keys
    /// put the next one straight on screen, so a sermon deck runs like slides.
    /// </summary>
    public async Task ImportSlidesAsync(string path)
    {
        if (!MayAdd) return;
        var work = Path.Combine(Path.GetTempPath(), "nexora-slides-" + Guid.NewGuid().ToString("N")[..8]);
        var folder = SlideImport.SafeName(Path.GetFileNameWithoutExtension(path));
        Adding = true;
        AddProgress = 0;
        try
        {
            var progress = new Progress<string>(t => AddStatus = t);
            var pictures = await SlideImport.ToPicturesAsync(path, work, progress);
            if (!Folders.Contains(folder)) Folders.Add(folder);
            await AddFilesAsync(pictures, folder);
            SelectedFolder = folder;
            Live.RaiseToast($"{pictures.Count} slides from {Path.GetFileName(path)} are in the folder \"{folder}\".");
        }
        catch (SlideImportException ex) { Live.RaiseToast(ex.Message, true); }
        catch (Exception ex)
        {
            AppLog.Write("Slide import: " + ex);
            Live.RaiseToast($"Could not import {Path.GetFileName(path)}: {ex.Message}", true);
        }
        finally
        {
            Adding = false;
            AddStatus = "";
            try { Directory.Delete(work, true); } catch (Exception) { }
        }
    }

    /// <summary>A whole folder from disk becomes a folder in the bin, with the same name.</summary>
    public Task AddFolderAsync(string dir)
    {
        var files = Directory.EnumerateFiles(dir).Where(f => LiveServer.MediaKindOf(f) is not null).OrderBy(f => f).ToList();
        if (files.Count == 0)
        {
            Live.RaiseToast("No videos, pictures or sound files in that folder.", true);
            return Task.CompletedTask;
        }
        var name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (!Folders.Contains(name)) Folders.Add(name);
        return AddFilesAsync(files, name);
    }

    private static void TryCopy(string from, string name)
    {
        try
        {
            var to = Path.Combine(AppPaths.VideosDir, name);
            if (!File.Exists(to) && new FileInfo(from).Length < 50L * 1024 * 1024) File.Copy(from, to);
        }
        catch (Exception) { }
    }

    // ---------- Organising ----------

    [ObservableProperty] private string _newFolder = "";

    [RelayCommand]
    private void MakeFolder()
    {
        var name = NewFolder.Trim();
        if (name.Length == 0) return;
        if (name.Length > 60) name = name[..60];
        if (!Folders.Contains(name)) Folders.Add(name);
        SelectedFolder = name;
        NewFolder = "";
        // Moves the picked file there too, when one is picked: the quickest way to sort.
        if (Picked is { } p && string.IsNullOrEmpty(p.Info.Folder)) MoveTo(p, name);
    }

    /// <summary>Saves the picked file's title and folder.</summary>
    [RelayCommand]
    private void SavePicked()
    {
        if (Picked is not { } p) return;
        var title = PickedTitle.Trim().Length == 0 ? p.Info.Title : PickedTitle.Trim();
        var folder = string.IsNullOrWhiteSpace(PickedFolder) ? null : PickedFolder.Trim();
        if (title == p.Info.Title && folder == p.Info.Folder) return;
        Save(Items.Select(i => i == p ? i.Info with { Title = title, Folder = folder } : i.Info), Playlist.Select(i => i.Info.File));
    }

    private void MoveTo(MediaBinItem item, string? folder) =>
        Save(Items.Select(i => i == item ? i.Info with { Folder = folder } : i.Info), Playlist.Select(i => i.Info.File));

    [RelayCommand]
    private void RemoveItem(MediaBinItem item)
    {
        if (NowPlaying?.Media.File == item.Info.File)
        {
            Live.RaiseToast("Stop it before removing it.", true);
            return;
        }
        Save(Items.Where(i => i != item).Select(i => i.Info), Playlist.Where(i => i != item).Select(i => i.Info.File), [item.Info.File]);
        if (Picked == item) Picked = null;
    }

    [RelayCommand]
    private void AddToPlaylist(MediaBinItem item)
    {
        if (Playlist.Contains(item)) return;
        Save(Items.Select(i => i.Info), Playlist.Select(i => i.Info.File).Append(item.Info.File));
    }

    [RelayCommand]
    private void RemoveFromPlaylist(MediaBinItem item) =>
        Save(Items.Select(i => i.Info), Playlist.Where(i => i != item).Select(i => i.Info.File));

    [RelayCommand]
    private void PlaylistUp(MediaBinItem item)
    {
        var list = Playlist.ToList();
        var at = list.IndexOf(item);
        if (at <= 0) return;
        (list[at - 1], list[at]) = (list[at], list[at - 1]);
        Save(Items.Select(i => i.Info), list.Select(i => i.Info.File));
    }

    [RelayCommand]
    private void ClearPlaylist() => Save(Items.Select(i => i.Info), []);

    private void Save(IEnumerable<MediaInfo> items, IEnumerable<string> playlist, IReadOnlyList<string>? removed = null)
    {
        if (!MayEdit || Live.Client is not { } c) return;
        _ = c.SendAsync(new SaveMediaBin(items.ToList(), playlist.ToList(), removed));
    }

    // ---------- Live streams ----------

    public static IReadOnlyList<int> HeightChoices => StreamLinks.Heights;
    public static IReadOnlyList<int> BufferChoices => StreamLinks.Buffers;

    [ObservableProperty] private bool _streamFormOpen;
    [ObservableProperty] private string _streamTitle = "";
    [ObservableProperty] private string _streamUrl = "";
    [ObservableProperty] private int _streamHeight = 1080;
    [ObservableProperty] private int _streamBuffer = 3000;
    [ObservableProperty] private string _streamFormProblem = "";
    private string? _editingStream;

    public bool PickedIsStream => Picked?.Info.IsStream == true;
    public string PickedLink => Picked?.Info.Stream?.Url ?? "";
    public string StreamFormTitle => _editingStream is null ? "Add a live stream" : "Change the stream";
    public string StreamFormHint => StreamUrl.Trim().Length == 0
        ? "Paste HQ's YouTube or Facebook live link, or an HLS (.m3u8), RTMP, RTSP or SRT address. Save it once: it stays in the bin for every service."
        : StreamLinks.Problem(StreamUrl) ?? $"{StreamLinks.Describe(StreamUrl)} link" + (StreamLinks.NeedsReading(StreamUrl) ? ": the Live Output PC reads it with yt-dlp, then plays it." : ": played as it is.");
    public bool HasStreamFormProblem => StreamFormProblem.Length > 0;

    /// <summary>yt-dlp on the Live Output PC, and when it last looked for an update.</summary>
    public string LinkReaderText => Live.Engine.LinkReader ?? "Start the output windows on the Live Output PC to pull streams.";

    /// <summary>Why the picked (or playing) stream is not showing, if it is not.</summary>
    public string StreamProblem => Live.Engine.LiveStream is { Ok: false, Problem: { } p } s && (s.File == Picked?.Info.File || s.File == NowPlaying?.Media.File) ? p : "";
    public bool HasStreamProblem => StreamProblem.Length > 0;

    partial void OnStreamUrlChanged(string value)
    {
        StreamFormProblem = "";
        OnPropertyChanged(nameof(StreamFormHint));
    }

    partial void OnStreamFormProblemChanged(string value) => OnPropertyChanged(nameof(HasStreamFormProblem));

    [RelayCommand]
    private void NewStream()
    {
        _editingStream = null;
        StreamTitle = "";
        StreamUrl = "";
        StreamHeight = 1080;
        StreamBuffer = 3000;
        StreamFormProblem = "";
        StreamFormOpen = true;
        OnPropertyChanged(nameof(StreamFormTitle));
    }

    [RelayCommand]
    private void EditStream()
    {
        if (Picked?.Info is not { IsStream: true, Stream: { } src } info) return;
        _editingStream = info.File;
        StreamTitle = info.Title;
        StreamUrl = src.Url;
        StreamHeight = src.MaxHeight;
        StreamBuffer = src.BufferMs;
        StreamFormProblem = "";
        StreamFormOpen = true;
        OnPropertyChanged(nameof(StreamFormTitle));
    }

    [RelayCommand]
    private void CloseStreamForm() => StreamFormOpen = false;

    [RelayCommand]
    private async Task SaveStreamLink()
    {
        if (!MayAdd || Live.Client is not { } c) return;
        var url = StreamUrl.Trim();
        if (StreamLinks.Problem(url) is { } problem)
        {
            StreamFormProblem = problem;
            return;
        }
        var folder = _editingStream is not null ? Picked?.Info.Folder : SelectedFolder is null or AllFolders ? null : SelectedFolder;
        var title = StreamTitle.Trim();
        var editing = _editingStream;
        await c.SendAsync(new SaveStream(editing, title, new LiveLink(url, StreamHeight, StreamBuffer), folder));
        StreamFormOpen = false;
        // Pick the new one when it arrives, so it starts connecting on the Live Output PC straight away.
        var known = Items.Select(i => i.Info.File).ToHashSet();
        _pickWhenArrives = editing is null ? known : null;
    }

    private HashSet<string>? _pickWhenArrives;

    [RelayCommand]
    private Task UpdateLinkReader()
    {
        Live.RaiseToast("Looking for a newer yt-dlp on the Live Output PC…");
        return Live.Client is { } c ? c.SendAsync(new EngineCommand(EngineAction.UpdateLinkReader)) : Task.CompletedTask;
    }

    private DateTime _lastStill;
    private bool _stillBusy;

    /// <summary>The picked stream's latest picture from the Live Output PC, every two seconds.</summary>
    private void RefreshStill()
    {
        if (Picked is not { Info.IsStream: true } item || _stillBusy) return;
        if (DateTime.UtcNow - _lastStill < TimeSpan.FromSeconds(2)) return;
        if (Live.Engine.LiveStream is not { Ok: true } st || st.File != item.Info.File) return;
        _lastStill = DateTime.UtcNow;
        _stillBusy = true;
        _ = Task.Run(async () =>
        {
            try { return await MediaThumbs.FreshAsync(LiveStream.SnapshotName(item.Info.File)); }
            finally { _stillBusy = false; }
        }).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully && t.Result is { } bmp) item.Thumb = bmp;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    public bool LoadServiceItem(ServiceItem item)
    {
        if (item.Kind != ServiceItemKind.Media || Items.FirstOrDefault(i => i.Info.File == item.Ref) is not { } it) return false;
        if (!Shown.Contains(it)) SelectedFolder = AllFolders;
        Picked = it;
        return true;
    }

    // ---------- Keys ----------

    public bool HandleKey(Key key, KeyModifiers modifiers)
    {
        if (modifiers != KeyModifiers.None) return false;
        switch (key)
        {
            case Key.Space:
                _ = PlayPause();
                return true;
            case Key.Enter:
                _ = Play();
                return true;
            case Key.Escape:
                _ = StopMedia();
                return true;
            case Key.Down or Key.Right:
                Step(1);
                return true;
            case Key.Up or Key.Left:
                Step(-1);
                return true;
            case Key.N:
                _ = PlayNext();
                return true;
        }
        return false;
    }

    private void Step(int by)
    {
        if (Shown.Count == 0) return;
        var at = Picked is null ? -1 : Shown.IndexOf(Picked);
        var next = Shown[Math.Clamp(at + by, 0, Shown.Count - 1)];
        if (next == Picked) return;
        Picked = next;
        // Clicking through pictures (an imported slide deck): while a picture is up, the next one goes up too.
        if (NowPlaying is { Media.Kind: MediaKind.Image } && next.Info.Kind == MediaKind.Image) _ = Play();
    }

    public override void OnLeave()
    {
        _tick.Stop();
        _preload.Stop();
        base.OnLeave();
    }
}

/// <summary>A file in the media bin, with its thumbnail (fetched from the Live Output PC once).</summary>
public sealed partial class MediaBinItem : ObservableObject
{
    public MediaBinItem(MediaInfo info)
    {
        Info = info;
        if (info.Thumbnail is { } t) _ = LoadThumbAsync(t);
    }

    public MediaInfo Info { get; }
    /// <summary>The thumbnail (or the picture itself) on this PC, for the inspector's colour preview.</summary>
    public string? ThumbPath { get; private set; }
    public string Title => Info.Title;
    public string Icon => Info.Kind switch { MediaKind.Image => "image", MediaKind.Audio => "music", MediaKind.Stream => "broadcast", _ => "film" };
    public bool IsStream => Info.IsStream;
    public bool IsSound => Info.Kind == MediaKind.Audio;
    public bool HasProblem => Info.Problem is not null;
    public string Problem => Info.Problem ?? "";
    public string KindText => Info.Kind switch { MediaKind.Image => "Picture", MediaKind.Audio => "Sound", MediaKind.Stream => "Live · " + (Info.Codec ?? "link"), _ => "Video" };
    public string Length => Info.Kind == MediaKind.Image ? "" : Info.IsStream ? "LIVE" : Info.DurationSeconds > 0
        ? TimeSpan.FromSeconds(Math.Round(Info.DurationSeconds)).ToString(Info.DurationSeconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss") : "?:??";
    public string Details => Info.Kind switch
    {
        MediaKind.Image => $"Picture · {Info.Width}×{Info.Height}",
        MediaKind.Audio => $"Sound · {Length}{(Info.Codec is { } c ? " · " + c.ToUpperInvariant() : "")}",
        MediaKind.Stream => $"Live stream · {Info.Codec ?? "link"} · up to {StreamLinks.HeightText(Info.Stream?.MaxHeight ?? 0)} · {StreamLinks.BufferText(Info.Stream?.BufferMs ?? 3000)}",
        _ => $"Video · {Length} · {(Info.Height > 0 ? Info.Height + "p" : "size unknown")}{(Info.Codec is { } c2 ? " · " + c2.ToUpperInvariant() : "")}",
    };

    [ObservableProperty] private Bitmap? _thumb;
    [ObservableProperty] private bool _isOn;
    [ObservableProperty] private bool _isPicked;
    [ObservableProperty] private bool _inPlaylist;

    public bool NoThumb => Thumb is null;
    partial void OnThumbChanged(Bitmap? value) => OnPropertyChanged(nameof(NoThumb));

    private async Task LoadThumbAsync(string name)
    {
        try
        {
            var path = await MediaThumbs.EnsureAsync(name);
            if (path is null) return;
            ThumbPath = path;
            OnPropertyChanged(nameof(ThumbPath));
            var bmp = await Task.Run(() =>
            {
                using var fs = File.OpenRead(path);
                return Bitmap.DecodeToWidth(fs, 320);
            });
            Thumb = bmp;
        }
        catch (Exception) { }
    }
}

/// <summary>Thumbnails and pictures for previews: on the Live Output PC they are already here; other PCs fetch them once.</summary>
public static class MediaThumbs
{
    private static readonly Dictionary<string, Task<string?>> Pending = new();

    public static Task<string?> EnsureAsync(string name)
    {
        if (name.Contains('/') || name.Contains('\\') || name.Contains("..")) return Task.FromResult<string?>(null);
        var path = Path.Combine(AppPaths.VideosDir, name);
        if (File.Exists(path)) return Task.FromResult<string?>(path);
        lock (Pending)
        {
            if (Pending.TryGetValue(name, out var t)) return t;
            t = FetchAsync(name, path);
            Pending[name] = t;
            return t;
        }
    }

    /// <summary>A picture that changes (a stream's latest still): read again every time, never kept.</summary>
    public static async Task<Bitmap?> FreshAsync(string name)
    {
        if (name.Contains('/') || name.Contains('\\') || name.Contains("..")) return null;
        try
        {
            var path = Path.Combine(AppPaths.VideosDir, name);
            if (!Nexora.App.Services.AppServices.Instance.IsLiveOutputPc)
            {
                if (Nexora.App.Services.AppServices.Instance.Client is not { } c) return null;
                var tmp = Path.Combine(Path.GetTempPath(), "nexora-still-" + name);
                if (!await c.DownloadMediaAsync(name, tmp)) return null;
                path = tmp;
            }
            if (!File.Exists(path)) return null;
            await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Bitmap.DecodeToWidth(fs, 480);
        }
        catch (Exception) { return null; }
    }

    private static async Task<string?> FetchAsync(string name, string path)
    {
        try
        {
            if (Nexora.App.Services.AppServices.Instance.Client is not { } c) return null;
            return await c.DownloadMediaAsync(name, path) ? path : null;
        }
        catch (Exception) { return null; }
        finally
        {
            lock (Pending) Pending.Remove(name);
        }
    }
}

/// <summary>Words for the stream quality and buffer choices.</summary>
public static class StreamText
{
    public static readonly Avalonia.Data.Converters.IValueConverter Height =
        new Avalonia.Data.Converters.FuncValueConverter<int, string>(h => StreamLinks.HeightText(h));

    public static readonly Avalonia.Data.Converters.IValueConverter Buffer =
        new Avalonia.Data.Converters.FuncValueConverter<int, string>(ms => StreamLinks.BufferText(ms));
}
