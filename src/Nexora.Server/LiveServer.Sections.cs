using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Nexora.Core.Live;
using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.Server;

/// <summary>Songs, the other sections, media, cameras, the output engine, backups and updates.</summary>
public sealed partial class LiveServer
{
    private Timer? _clock;
    private EngineStatus? _engine;
    private DateTime _lastBackupCheck = DateTime.MinValue;

    /// <summary>Raised when an admin uploaded a backup to restore: the app restarts its server to apply it.</summary>
    public event Action<string>? RestoreRequested;

    private LiveSnapshot Snap() => _live.Snapshot(Clients()) with { Engine = _engine };

    // ---------------- Clock ----------------

    private void StartClock()
    {
        _live.SetModes(_store.Modes with { Rehearsal = false });
        _clock = new Timer(_ => Tick(), null, TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(500));
    }

    private void Tick()
    {
        try
        {
            IReadOnlyList<LiveState.ClockAction> actions;
            bool changed;
            lock (_gate)
            {
                var before = _live.Version;
                actions = _live.Tick(DateTime.UtcNow);
                foreach (var a in actions)
                {
                    switch (a.Action)
                    {
                        case ZeroAction.ShowLogo:
                            foreach (var sc in _live.Screens.Where(x => x.Kind == ScreenKind.Audience)) _live.SetMaster(sc.Id, MasterMode.Logo);
                            break;
                        case ZeroAction.StopAnnouncements:
                            _live.ClearSourceEverywhere(SectionKind.Announcements);
                            break;
                    }
                    _log.Write($"Countdown reached zero: {a.Action}");
                }
                changed = _live.Version != before;
                if (changed) Persist();
            }
            if (changed) BroadcastSnapshot();
            NightlyBackup();
        }
        catch (Exception ex)
        {
            _log.Write("Clock: " + ex.Message);
        }
    }

    // ---------------- Messages ----------------

    private void HandleMore(Session s, Message msg)
    {
        switch (msg)
        {
            case SaveSongs m: OnSaveSongs(s, m); break;
            case DeleteSongs m: OnDeleteSongs(s, m); break;
            case SaveSongList m: OnSaveSongList(s, m); break;
            case SaveServiceOrder m: OnSaveServiceOrder(s, m); break;
            case SaveMacros or RunMacro or SaveMidiTriggers or SaveRemoteSettings: HandleMacros(s, msg); break;
            case SavePlanningCenter or AskPlanningCenter or ImportPlan: HandlePlanningCenter(s, msg); break;
            case GoToServiceItem m: OnGoToServiceItem(s, m); break;
            case LogSongUse m:
                if (_store.Song(m.SongId) is { } song) _store.LogSongUse(song, DateTime.Now.ToString("yyyy-MM-dd"));
                break;
            case SaveTheme m: OnSaveSectionTheme(s, m); break;
            case DeleteTheme m: OnDeleteSectionTheme(s, m); break;
            case SaveLyricsSettings m:
                if (!s.User!.IsAdmin && !s.User.Roles.HasFlag(Role.Lyrics)) return;
                _store.LyricsSettings = m.Settings;
                LibraryChanged();
                break;
            case SaveAnnouncements m:
                if (!MayOperate(s.User!, Role.Announcements)) { Deny(s); return; }
                _store.Announcements = m.Slides.Take(300)
                    .Select(x => x.Boxes is null ? x : x with { Boxes = x.Boxes.Take(20).Select(b => b.Clamped()).ToList() }).ToList();
                LibraryChanged();
                break;
            case SavePeople m:
                if (!MayOperate(s.User!, Role.LowerThirds)) { Deny(s); return; }
                _store.People = m.People.Take(500).ToList();
                _store.TodayPeople = m.Today.Take(40).ToList();
                _store.LowerThirdDefaults = m.Defaults;
                LibraryChanged();
                break;
            case SaveCountdownPresets m:
                if (!MayOperate(s.User!, Role.Countdown)) { Deny(s); return; }
                _store.CountdownPresets = m.Presets.Take(40).ToList();
                LibraryChanged();
                break;
            case SaveMinisters m:
                if (!MayOperate(s.User!, Role.Countdown)) { Deny(s); return; }
                _store.Ministers = m.Ministers.Take(40)
                    .Select(x => x with { Name = x.Name.Length > 120 ? x.Name[..120] : x.Name, Purpose = x.Purpose.Length > 120 ? x.Purpose[..120] : x.Purpose, Minutes = Math.Clamp(x.Minutes, 1, 360) })
                    .ToList();
                LibraryChanged();
                break;
            case SaveStage m:
                if (!MayOperate(s.User!, Role.Countdown) && !s.User!.MayRunLiveOutput) { Deny(s); return; }
                _store.StageLayout = m.Layout with
                {
                    Boxes = m.Layout.Boxes?.Take(30).Select(b => b.Clamped() with { Text = b.Text is { Length: > 200 } t ? t[..200] : b.Text }).ToList(),
                };
                _store.SermonPoints = m.SermonPoints.Take(60).ToList();
                LibraryChanged();
                SendToEngines(new EngineSettings(_store.Broadcast, _store.StageLayout));
                break;
            case SetModes m: OnSetModes(s, m); break;
            case MediaCommand m: OnMedia(s, m); break;
            case MediaPreload m:
                if (!MayPlayMedia(s.User!)) { Deny(s); return; }
                // A stream goes with its link from the bin (never one a PC made up).
                MediaInfo? stream;
                lock (_gate) stream = _store.MediaBin.FirstOrDefault(x => x.File == m.File && x.IsStream);
                SendToEngines(new MediaPreload(m.File, stream));
                break;
            case SaveMediaBin m: OnSaveMediaBin(s, m); break;
            case SaveStream m: OnSaveStream(s, m); break;
            case CameraCommand m: OnCamera(s, m); break;
            case PropCommand m: OnProp(s, m); break;
            case AudienceMessage m: OnAudienceMessage(s, m); break;
            case SaveProps m: OnSaveProps(s, m); break;
            case SaveMessages m: OnSaveMessages(s, m); break;
            case SaveLooks m: OnSaveLooks(s, m); break;
            case SetLook m: OnSetLook(s, m); break;
            case BreakerCommand m: OnBreaker(s, m); break;
            case StingerCommand m: OnStinger(s, m); break;
            case SaveBreakers m: OnSaveBreakers(s, m); break;
            case LayoutCommand m: OnLayout(s, m); break;
            case SaveLayouts m: OnSaveLayouts(s, m); break;
            case SaveDeck m: OnSaveDeck(s, m); break;
            case DeleteDeck m: OnDeleteDeck(s, m); break;
            case EngineCommand m: OnEngineCommand(s, m); break;
            case SaveBroadcastSettings m:
                if (!s.User!.IsAdmin) { Deny(s); return; }
                if (Blocked(s)) return;
                var keep = _store.Broadcast;
                // An empty key from a form means "keep the key you have".
                var b = m.Settings with { StreamKey = string.IsNullOrEmpty(m.Settings.StreamKey) ? keep.StreamKey : m.Settings.StreamKey };
                _store.Broadcast = b;
                _log.Write($"{s.User.Name} changed recording and streaming settings");
                SendToEngines(new EngineSettings(b, _store.StageLayout));
                LibraryChanged();
                break;
        }
    }

    private static bool MayOperate(UserInfo u, Role role) => !u.IsTrainee && (u.IsAdmin || u.Roles.HasFlag(role));

    private static void Deny(Session s) => s.Send(new Notice("Your role cannot change that.", true));

    /// <summary>Service mode blocks settings changes, imports and updates while a service runs.</summary>
    private bool Blocked(Session s)
    {
        if (!_live.Modes.ServiceMode) return false;
        s.Send(new Notice("Service mode is on. Settings, imports and updates are locked until the Live Output operator turns it off.", true));
        return true;
    }

    /// <summary>Sends the library again to every PC (for example after a new version is offered).</summary>
    public void RefreshLibrary() => LibraryChanged();

    private void LibraryChanged()
    {
        _libraryCache = null;
        BroadcastLibrary();
    }

    // ---------------- Songs ----------------

    private void OnSaveSongs(Session s, SaveSongs m)
    {
        if (!MayOperate(s.User!, Role.Lyrics)) { Deny(s); return; }
        if (m.Songs.Count > 1 && Blocked(s)) return;
        var songs = m.Songs
            .Where(x => !string.IsNullOrWhiteSpace(x.Id) && !string.IsNullOrWhiteSpace(x.Title))
            .Take(1000)
            .Select(x => x with
            {
                Title = x.Title.Trim(),
                Parts = x.Parts.Where(p => p.Text.Trim().Length > 0).Take(60).ToList(),
                UpdatedUtc = DateTime.UtcNow,
            })
            .ToList();
        if (songs.Count == 0) return;
        _store.SaveSongs(songs);
        _log.Write(songs.Count == 1 ? $"{s.User!.Name} saved the song {songs[0].Title}" : $"{s.User!.Name} imported {songs.Count} songs");
        Broadcast(new SongsChanged(songs, [], _store.SongsVersion));
        LibraryChanged();
    }

    private void OnDeleteSongs(Session s, DeleteSongs m)
    {
        if (!MayOperate(s.User!, Role.Lyrics)) { Deny(s); return; }
        if (m.Ids.Count > 1 && Blocked(s)) return;
        _store.DeleteSongs(m.Ids);
        _log.Write($"{s.User!.Name} removed {m.Ids.Count} song(s)");
        Broadcast(new SongsChanged([], m.Ids, _store.SongsVersion));
        LibraryChanged();
    }

    private void OnSaveSongList(Session s, SaveSongList m)
    {
        if (!MayOperate(s.User!, Role.Lyrics)) { Deny(s); return; }
        _store.SongList = m.List with { Entries = m.List.Entries.Take(100).ToList() };
        LibraryChanged();
    }

    /// <summary>Anyone who runs a section (not a trainee) may plan and move the service order.</summary>
    private static bool MayPlanService(UserInfo u) => !u.IsTrainee && (u.IsAdmin || u.MayRunLiveOutput || u.Roles != Role.None);

    private void OnSaveServiceOrder(Session s, SaveServiceOrder m)
    {
        if (!MayPlanService(s.User!)) { Deny(s); return; }
        lock (_gate) _store.ServiceOrder = m.Order.Clamped();
        _log.Write($"{s.User!.Name} saved the service order ({m.Order.Items.Count} items)");
        LibraryChanged();
    }

    private void OnGoToServiceItem(Session s, GoToServiceItem m)
    {
        if (!MayPlanService(s.User!)) { Deny(s); return; }
        lock (_gate)
        {
            var order = _store.ServiceOrder;
            if (m.Id is not null && order.Items.All(i => i.Id != m.Id)) return;
            if (order.CurrentId == m.Id) return;
            _store.ServiceOrder = order with { CurrentId = m.Id };
        }
        LibraryChanged();
    }

    private void OnSaveSectionTheme(Session s, SaveTheme m)
    {
        var role = m.Kind switch { ThemeKind.Lyrics => Role.Lyrics, ThemeKind.Announcements => Role.Announcements, _ => Role.Scripture };
        if (!MayOperate(s.User!, role)) { Deny(s); return; }
        var t = m.Theme;
        if (string.IsNullOrWhiteSpace(t.Id) || string.IsNullOrWhiteSpace(t.Name)) { s.Send(new Notice("A theme needs a name.", true)); return; }
        var list = _store.Themes(m.Kind).ToList();
        var i = list.FindIndex(x => x.Id == t.Id);
        if (i >= 0) list[i] = t; else list.Add(t);
        if (list.Count > 60) { s.Send(new Notice("Up to 60 themes are supported.", true)); return; }
        _store.SetThemes(m.Kind, list);
        _log.Write($"{s.User!.Name} saved the {m.Kind} theme {t.Name}");
        LibraryChanged();
    }

    private void OnDeleteSectionTheme(Session s, DeleteTheme m)
    {
        var role = m.Kind switch { ThemeKind.Lyrics => Role.Lyrics, ThemeKind.Announcements => Role.Announcements, _ => Role.Scripture };
        if (!MayOperate(s.User!, role)) { Deny(s); return; }
        var list = _store.Themes(m.Kind).Where(x => x.Id != m.ThemeId).ToList();
        if (list.Count == 0) { s.Send(new Notice("Keep at least one theme.", true)); return; }
        _store.SetThemes(m.Kind, list);
        if (m.Kind == ThemeKind.Lyrics && _store.LyricsSettings.DefaultThemeId == m.ThemeId)
            _store.LyricsSettings = _store.LyricsSettings with { DefaultThemeId = list[0].Id };
        LibraryChanged();
    }

    // ---------------- Live Output operator ----------------

    private void OnSetModes(Session s, SetModes m)
    {
        if (!s.User!.MayRunLiveOutput) { Deny(s); return; }
        var modes = m.Modes with { Booth = m.Modes.Booth is { } b ? (b.Length > 200 ? b[..200] : b) : null };
        lock (_gate)
        {
            var before = _live.Modes;
            _live.SetModes(modes);
            _store.Modes = modes;
            Persist();
            if (before.ServiceMode != modes.ServiceMode) _log.Write($"{s.User.Name} turned Service mode {(modes.ServiceMode ? "on" : "off")}");
            if (before.Rehearsal != modes.Rehearsal) _log.Write($"{s.User.Name} turned Rehearsal mode {(modes.Rehearsal ? "on" : "off")}");
        }
        if (modes.Rehearsal) SendToEngines(new EngineCommand(EngineAction.StopRecording));
        BroadcastSnapshot();
    }

    private static bool MayPlayMedia(UserInfo u) => u.MayRunLiveOutput || MayOperate(u, Role.Media);

    /// <summary>
    /// The media layer: one source owned by the Live Output PC (any PC with the Media role drives it).
    /// It goes to the audience screens (with the recording and stream) and/or the Stage Monitor, as the play says.
    /// </summary>
    private void OnMedia(Session s, MediaCommand m)
    {
        if (!MayPlayMedia(s.User!)) { Deny(s); return; }
        lock (_gate)
        {
            var src = EnsureLiveSource(SectionKind.Media, s.User!.Name);
            MediaPlay? play = m.Play;
            if (play is { Media.IsStream: true })
            {
                // The link comes from the bin, so only streams someone with the Media role saved can play.
                var saved = _store.MediaBin.FirstOrDefault(x => x.File == play.Media.File && x.IsStream);
                if (saved is null)
                {
                    s.Send(new Notice("That stream is no longer in the media bin.", true));
                    return;
                }
                play = play with { Media = saved };
            }
            var before = _live.Source(src.Key)?.Current?.Media;
            if (play is { Playing: true }) play = play with { StartUtc = DateTime.UtcNow.AddSeconds(-Math.Max(0, play.PausedAt)) };
            // Starting something new is a send: a breaker on those screens comes down (pause and carry on are not).
            if (play is { Playing: true } && (before is null || before.Id != play.Id || before.Media.File != play.Media.File))
                foreach (var sc in _live.Screens.Where(x => x.Kind == ScreenKind.Stage ? play.Stage : play.Audience))
                {
                    if (_live.BreakerOn(sc.Id) is not null) _live.NoteSend(sc.Id);
                    // A layout without the media in it comes down, so the video is seen.
                    if (play.Media.Kind != MediaKind.Audio) _live.Showing(sc.Id, src.Key);
                }
            if (play is not null)
                foreach (var sc in _live.Screens)
                {
                    var want = sc.Kind == ScreenKind.Stage ? play.Stage : play.Audience;
                    var now = _live.Source(src.Key)?.Routes.GetValueOrDefault(sc.Id) == RouteState.Live;
                    if (want && !now) _live.Pin(src.Key, sc.Id);
                    else if (!want && now) _live.Unroute(src.Key, sc.Id);
                }
            _live.SetContent(src.Key, play is null ? null : new SlideContent(play.Media.Title, Media: play));
            Persist();
            if (play is not null) _log.Write($"{s.User.Name}: {(play.Playing ? "play" : "cue")} {play.Media.Title}");
        }
        BroadcastSnapshot();
    }

    /// <summary>Folders, titles, order and the playlist. Files dropped from the bin are deleted unless something is playing them.</summary>
    private void OnSaveMediaBin(Session s, SaveMediaBin m)
    {
        if (!MayPlayMedia(s.User!)) { Deny(s); return; }
        lock (_gate)
        {
            var known = _store.MediaBin.ToDictionary(x => x.File);
            // Only files the server knows about: titles and folders can change, the checked details cannot.
            var items = m.Items.Where(x => known.ContainsKey(x.File)).DistinctBy(x => x.File)
                .Select(x => known[x.File] with { Title = Clip(x.Title, 120), Folder = string.IsNullOrWhiteSpace(x.Folder) ? null : Clip(x.Folder.Trim(), 60),
                    Adjust = x.Adjust?.Clamped() is { IsNone: false } a ? a : null })
                .ToList();
            var playing = _live.Source(Sections.SourceKey(LiveState.LiveOutputPc, SectionKind.Media))?.Current?.Media?.Media.File;
            var removed = new HashSet<string>();
            foreach (var file in m.RemovedFiles ?? [])
            {
                if (file == playing || !known.TryGetValue(file, out var gone)) continue;
                if (_store.Breakers.FirstOrDefault(b => b.File == file) is { } used)
                {
                    s.Send(new Notice($"{gone.Title} is the video of the breaker {used.Name}. Delete the breaker first.", true));
                    continue;
                }
                removed.Add(file);
                items.RemoveAll(x => x.File == file);
                if (!gone.IsStream)
                    try { _options.RemoveMedia?.Invoke(gone); } catch (Exception ex) { _log.Write("Media remove: " + ex.Message); }
                _log.Write($"{s.User!.Name} removed {gone.Title} from the media bin");
            }
            // Anything not mentioned stays (another PC may have just added it).
            foreach (var x in known.Values) if (items.All(i => i.File != x.File) && !removed.Contains(x.File)) items.Add(x);
            _store.MediaBin = items;
            _store.MediaPlaylist = m.Playlist.Where(f => items.Any(i => i.File == f)).Take(200).ToList();
            RefreshBreakers();
        }
        LibraryChanged();
    }

    /// <summary>A stream link added to the bin, or changed (same file key).</summary>
    private void OnSaveStream(Session s, SaveStream m)
    {
        if (!MayPlayMedia(s.User!)) { Deny(s); return; }
        var url = m.Source.Url?.Trim() ?? "";
        if (StreamLinks.Problem(url) is { } problem)
        {
            s.Send(new Notice(problem, true));
            return;
        }
        var title = string.IsNullOrWhiteSpace(m.Title) ? StreamLinks.Describe(url) + " stream" : Clip(m.Title.Trim(), 120);
        var source = new LiveLink(url,
            StreamLinks.Heights.Contains(m.Source.MaxHeight) ? m.Source.MaxHeight : 1080,
            Math.Clamp(m.Source.BufferMs, 500, 15000));
        MediaInfo? changed;
        var replay = false;
        lock (_gate)
        {
            var old = m.File is { } f ? _store.MediaBin.FirstOrDefault(x => x.File == f && x.IsStream) : null;
            var file = old?.File ?? "stream-" + Guid.NewGuid().ToString("N")[..10];
            var info = new MediaInfo(file, title, MediaKind.Stream, 0, 0, 0, StreamLinks.Describe(url), null, null,
                string.IsNullOrWhiteSpace(m.Folder) ? null : Clip(m.Folder.Trim(), 60), source);
            var bin = _store.MediaBin.ToList();
            var at = old is null ? -1 : bin.FindIndex(x => x.File == old.File);
            if (at >= 0) bin[at] = info;
            else bin.Add(info);
            _store.MediaBin = bin;
            _log.Write($"{s.User!.Name} {(old is null ? "added" : "changed")} the stream {title}");
            changed = old is not null ? info : null;
            // Playing now: the screens take the new link (or quality) straight away.
            var key = Sections.SourceKey(LiveState.LiveOutputPc, SectionKind.Media);
            if (changed is not null && _live.Source(key)?.Current?.Media is { } now && now.Media.File == file)
            {
                _live.SetContent(key, new SlideContent(info.Title, Media: now with { Media = info }));
                Persist();
                replay = true;
            }
        }
        LibraryChanged();
        // It is the picked one (it was just changed from the Media section): the output engine reconnects to the new link.
        if (changed is not null) SendToEngines(new MediaPreload(changed.File, changed));
        if (replay) BroadcastSnapshot();
    }

    private static string Clip(string s, int max) => s.Length > max ? s[..max] : s;

    /// <summary>A file added to the media bin (by this PC or over the network), after its check.</summary>
    public void AddMedia(MediaInfo info)
    {
        lock (_gate)
        {
            var bin = _store.MediaBin.Where(x => x.File != info.File).ToList();
            var old = _store.MediaBin.FirstOrDefault(x => x.File == info.File);
            bin.Add(info with { Folder = info.Folder ?? old?.Folder, Title = old?.Title ?? info.Title, Adjust = old?.Adjust });
            _store.MediaBin = bin;
            RefreshBreakers();
        }
        LibraryChanged();
    }

    private void OnCamera(Session s, CameraCommand m)
    {
        if (!s.User!.MayRunLiveOutput) { Deny(s); return; }
        lock (_gate)
        {
            var src = EnsureLiveSource(SectionKind.Camera, s.User.Name);
            _live.SetContent(src.Key, m.Feed is null ? null : new SlideContent(m.Feed.Label, Caption: m.Feed.Source, Camera: m.Feed));
            // A camera put up from Live Output is a send to the screens it is on.
            if (m.Feed is not null)
                foreach (var (screenId, state) in _live.Source(src.Key)!.Routes)
                {
                    if (state != RouteState.Live) continue;
                    if (_live.BreakerOn(screenId) is not null) _live.NoteSend(screenId);
                    _live.Showing(screenId, src.Key);
                }
            Persist();
            _log.Write($"{s.User.Name}: direct camera {m.Feed?.Label ?? "off"}");
        }
        BroadcastSnapshot();
    }

    /// <summary>A source owned by the Live Output PC itself, pinned live on every audience screen and Broadcast the first time.</summary>
    private LiveState.SourceState EnsureLiveSource(SectionKind section, string user)
    {
        var key = Sections.SourceKey(LiveState.LiveOutputPc, section);
        var existed = _live.Source(key) is not null;
        var src = _live.RegisterSource(LiveState.LiveOutputPc, "Live Output", section, user);
        if (!existed)
            foreach (var sc in _live.Screens.Where(x => x.Kind is ScreenKind.Audience or ScreenKind.Broadcast))
                _live.Pin(key, sc.Id);
        return src;
    }

    private void OnEngineCommand(Session s, EngineCommand m)
    {
        if (m.Action == EngineAction.UpdateLinkReader ? !MayPlayMedia(s.User!) : !s.User!.MayRunLiveOutput) { Deny(s); return; }
        if (m.Action is EngineAction.StartRecording or EngineAction.StartStream && _live.Modes.Rehearsal)
        {
            s.Send(new Notice("Rehearsal mode is on. Turn it off to record or stream.", true));
            return;
        }
        if (!_sessions.Values.Any(x => x.Hello?.Kind == ClientKind.OutputEngine))
        {
            s.Send(new Notice("The output engine is not running. Press Restart output windows.", true));
            return;
        }
        SendToEngines(m);
        _log.Write($"{s.User.Name}: {m.Action}{(m.ServiceName is { } n ? " (" + n + ")" : "")}");
    }

    private void SendToEngines(Message m)
    {
        var json = Wire.Serialize(m);
        foreach (var x in _sessions.Values.Where(x => x.Hello?.Kind == ClientKind.OutputEngine)) x.SendRaw(json);
    }

    private void Broadcast(Message m)
    {
        var json = Wire.Serialize(m);
        foreach (var x in _sessions.Values.Where(x => x.Hello is not null)) x.SendRaw(json);
    }

    // ---------------- Versions and updates ----------------

    /// <summary>The newest version in the updates folder, or this Live Output PC's own version.</summary>
    private string OfferedVersion()
    {
        var best = _options.Version;
        if (_options.UpdatesDir is { } dir && File.Exists(Path.Combine(dir, "offered.txt")))
        {
            var v = File.ReadAllText(Path.Combine(dir, "offered.txt")).Trim();
            if (v.Length > 0) best = v;
        }
        return best;
    }

    /// <summary>True when a terminal runs an older NEXORA than the Live Output PC offers.</summary>
    private bool Outdated(Session owner) =>
        Version.TryParse(owner.Hello?.AppVersion, out var mine) && Version.TryParse(OfferedVersion(), out var offered) && mine < offered;

    // ---------------- HTTP: songs, usage, backups, updates ----------------

    private async Task<bool> HandleMoreHttpAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path.Value ?? "";
        bool CodeOk() => ctx.Request.Headers[Wire.CodeHeader].ToString().Trim() == _options.PairingCode().Trim();
        UserInfo? TokenUser() => _tokens.TryGetValue(ctx.Request.Headers[Wire.TokenHeader].ToString(), out var uid) ? _store.User(uid) : null;

        if (path == Wire.LibraryPath + "/songs" && HttpMethods.IsGet(ctx.Request.Method))
        {
            if (!CodeOk()) { ctx.Response.StatusCode = 403; return true; }
            ctx.Response.ContentType = "application/json";
            ctx.Response.Headers["X-Nexora-Songs-Version"] = _store.SongsVersion.ToString();
            await JsonSerializer.SerializeAsync(ctx.Response.Body, _store.Songs(), Wire.Options);
            return true;
        }
        if (path == Wire.LibraryPath + "/usage" && HttpMethods.IsGet(ctx.Request.Method))
        {
            if (!CodeOk()) { ctx.Response.StatusCode = 403; return true; }
            ctx.Response.ContentType = "application/json";
            await JsonSerializer.SerializeAsync(ctx.Response.Body, _store.SongUses(), Wire.Options);
            return true;
        }
        // A full copy for promoting a terminal, or the admin's one-click backup.
        if (path is Wire.LibraryPath + "/promote" or "/backup" && HttpMethods.IsGet(ctx.Request.Method))
        {
            if (path == "/backup" ? TokenUser() is not { IsAdmin: true } : !CodeOk()) { ctx.Response.StatusCode = 403; return true; }
            var tmp = Path.Combine(Path.GetTempPath(), $"nexora-backup-{Guid.NewGuid():N}.zip");
            try
            {
                await Task.Run(() => WriteBackup(tmp));
                ctx.Response.ContentType = "application/zip";
                await ctx.Response.SendFileAsync(tmp);
            }
            finally { TryDelete(tmp); }
            return true;
        }
        if (path == "/restore" && HttpMethods.IsPost(ctx.Request.Method))
        {
            if (TokenUser() is not { IsAdmin: true } admin) { ctx.Response.StatusCode = 403; return true; }
            if (_live.Modes.ServiceMode)
            {
                ctx.Response.StatusCode = 409;
                await ctx.Response.WriteAsync("Service mode is on. Turn it off before restoring a backup.");
                return true;
            }
            if (ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                limit.MaxRequestBodySize = 2L * 1024 * 1024 * 1024;
            var pending = Path.Combine(Path.GetTempPath(), $"nexora-restore-{Guid.NewGuid():N}.zip");
            await using (var fs = File.Create(pending)) await ctx.Request.Body.CopyToAsync(fs);
            if (!IsBackup(pending))
            {
                TryDelete(pending);
                ctx.Response.StatusCode = 400;
                await ctx.Response.WriteAsync("That file is not a NEXORA backup.");
                return true;
            }
            _log.Write($"{admin.Name} is restoring a backup");
            await ctx.Response.WriteAsync("ok");
            _ = Task.Run(async () =>
            {
                await Task.Delay(400);
                RestoreRequested?.Invoke(pending);
            });
            return true;
        }
        if (path == "/speech/index.json" && HttpMethods.IsGet(ctx.Request.Method))
        {
            var files = _options.SpeechDir is { } sd && Directory.Exists(sd)
                ? Directory.GetFiles(sd, "ggml-*.bin").Select(f => new FileInfo(f)).Select(f => new { name = f.Name, size = f.Length }).ToList()
                : [];
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync(JsonSerializer.Serialize(files));
            return true;
        }
        if (path.StartsWith("/speech/") && HttpMethods.IsGet(ctx.Request.Method) && _options.SpeechDir is { } speech)
        {
            var name = path["/speech/".Length..];
            if (!SafeName(name) || !name.StartsWith("ggml-") || !name.EndsWith(".bin") || !File.Exists(Path.Combine(speech, name))) { ctx.Response.StatusCode = 404; return true; }
            ctx.Response.ContentType = "application/octet-stream";
            await ctx.Response.SendFileAsync(Path.Combine(speech, name));
            return true;
        }
        if (path.StartsWith("/updates/") && HttpMethods.IsGet(ctx.Request.Method) && _options.UpdatesDir is { } updates)
        {
            var name = path["/updates/".Length..];
            if (!SafeName(name) || !File.Exists(Path.Combine(updates, name))) { ctx.Response.StatusCode = 404; return true; }
            ctx.Response.ContentType = name.EndsWith(".json") ? "application/json" : "application/octet-stream";
            await ctx.Response.SendFileAsync(Path.Combine(updates, name));
            return true;
        }
        return false;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    public const string BackupMarker = "nexora-backup.json";

    /// <summary>
    /// One zip with everything a Live Output PC needs: the library (users, settings, songs, themes),
    /// imported Bibles, uploaded media and this PC's settings. Videos and recordings are not included.
    /// </summary>
    public void WriteBackup(string zipPath)
    {
        var dbCopy = Path.Combine(Path.GetTempPath(), $"nexora-db-{Guid.NewGuid():N}.db");
        try
        {
            _store.BackupTo(dbCopy);
            using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
            zip.CreateEntryFromFile(dbCopy, "library/nexora-library.db", CompressionLevel.Optimal);
            void AddDir(string? dir, string prefix)
            {
                if (dir is null || !Directory.Exists(dir)) return;
                foreach (var f in Directory.GetFiles(dir).Where(f => !Path.GetFileName(f).StartsWith('.')))
                    zip.CreateEntryFromFile(f, prefix + Path.GetFileName(f), CompressionLevel.Fastest);
            }
            AddDir(_options.BiblesDir, "library/bibles/");
            AddDir(_options.MediaDir, "library/media/");
            if (_options.ConfigFile is { } cfg && File.Exists(cfg)) zip.CreateEntryFromFile(cfg, "live-output-pc.json");
            var marker = zip.CreateEntry(BackupMarker);
            using (var w = new StreamWriter(marker.Open(), Encoding.UTF8))
                w.Write(JsonSerializer.Serialize(new { app = "NEXORA", version = _options.Version, created = DateTime.UtcNow, server = _options.ServerName(), serverId = ServerId }));
        }
        finally { TryDelete(dbCopy); }
    }

    public static bool IsBackup(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            return zip.GetEntry(BackupMarker) is not null && zip.GetEntry("library/nexora-library.db") is not null;
        }
        catch { return false; }
    }

    /// <summary>One backup a night (after 2 AM, or at first start after), keeping the last 30.</summary>
    private void NightlyBackup()
    {
        if (_options.BackupsDir is not { } dir) return;
        var now = DateTime.Now;
        if (now - _lastBackupCheck < TimeSpan.FromMinutes(5)) return;
        _lastBackupCheck = now;
        if (now.Hour < 2) return;
        try
        {
            Directory.CreateDirectory(dir);
            var name = $"NEXORA backup {now:yyyy-MM-dd}.zip";
            if (File.Exists(Path.Combine(dir, name))) return;
            if (_live.Modes.ServiceMode) return; // never during a service
            var tmp = Path.Combine(dir, "." + name + ".part");
            WriteBackup(tmp);
            File.Move(tmp, Path.Combine(dir, name), overwrite: true);
            foreach (var old in Directory.GetFiles(dir, "NEXORA backup *.zip").OrderByDescending(f => f).Skip(30)) TryDelete(old);
            _log.Write("Nightly backup saved: " + name);
        }
        catch (Exception ex)
        {
            _log.Write("Nightly backup failed: " + ex.Message);
        }
    }
}
