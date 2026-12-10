using Nexora.Core.Model;

namespace Nexora.Core.Live;

/// <summary>
/// The Live Output routing engine. It decides what each named screen shows from
/// the terminals' content and the pin / take down / bring back routing.
/// Not thread-safe: the server applies commands one at a time, in arrival order.
/// </summary>
public sealed class LiveState
{
    private readonly List<ScreenInfo> _screens = [];
    private readonly Dictionary<string, SourceState> _sources = new();
    private readonly Dictionary<string, FrameState> _frames = new();
    private long _sequence;

    public long Version { get; private set; }

    /// <summary>Service mode, rehearsal mode and the booth message.</summary>
    public LiveModes Modes { get; private set; } = new();

    public void SetModes(LiveModes modes)
    {
        if (modes == Modes) return;
        Modes = modes;
        Touch();
    }

    /// <summary>The pc id used for sources the Live Output operator owns (media, a direct camera).</summary>
    public const string LiveOutputPc = "live-output";

    public IReadOnlyList<ScreenInfo> Screens => _screens;

    public sealed class SourceState
    {
        public required string Key { get; init; }
        public required string PcId { get; init; }
        public required SectionKind Section { get; init; }
        public string PcName { get; set; } = "";
        public string? UserName { get; set; }
        public bool Online { get; set; }
        public SlideContent? Current { get; set; }
        public Dictionary<string, RouteState> Routes { get; } = new();

        public string Label => $"{Sections.Get(Section).Title} · {PcName}";
        public SectionDefinition Definition => Sections.Get(Section);
    }

    private sealed class FrameState
    {
        public MasterMode Master { get; set; }
        public List<LayerItem> Items { get; } = [];
        public List<PropInfo> Props { get; } = [];
        public MessageShow? Message { get; set; }
        public BreakerShow? Breaker { get; set; }
        public BreakerShow? Stinger { get; set; }
        public long Cut { get; set; }
        public ScreenLayout? Layout { get; set; }
    }

    // ---------- Looks, props and messages ----------

    /// <summary>The Look every screen is in.</summary>
    public Look Look { get; private set; } = Look.Normal;

    public void SetLook(Look? look)
    {
        look ??= Look.Normal;
        if (look == Look) return;
        Look = look;
        Touch();
    }

    /// <summary>Puts a prop up on a screen (again: moves it to the top), or takes it down.</summary>
    public void SetProp(string screenId, PropInfo prop, bool on)
    {
        if (!_frames.TryGetValue(screenId, out var f)) return;
        f.Props.RemoveAll(p => p.Id == prop.Id);
        if (on) f.Props.Add(prop);
        Touch();
    }

    /// <summary>The props library changed: props on screen follow their new settings, deleted ones come down.</summary>
    public void UpdateProps(IReadOnlyList<PropInfo> library)
    {
        var changed = false;
        foreach (var f in _frames.Values)
            for (var i = f.Props.Count - 1; i >= 0; i--)
            {
                var now = library.FirstOrDefault(p => p.Id == f.Props[i].Id);
                if (now == f.Props[i]) continue;
                if (now is null) f.Props.RemoveAt(i);
                else f.Props[i] = now;
                changed = true;
            }
        if (changed) Touch();
    }

    public void SetMessage(string screenId, MessageShow? show)
    {
        if (!_frames.TryGetValue(screenId, out var f)) return;
        f.Message = show;
        Touch();
    }

    public void ClearProps(string screenId)
    {
        if (!_frames.TryGetValue(screenId, out var f) || f.Props.Count == 0) return;
        f.Props.Clear();
        Touch();
    }

    // ---------- Breakers ----------

    /// <summary>Puts a breaker up on a screen until the next send there (null: takes it down). Not on the Stage Monitor.</summary>
    public void SetBreaker(string screenId, BreakerShow? show)
    {
        if (!_frames.TryGetValue(screenId, out var f) || Screen(screenId) is not { Kind: not ScreenKind.Stage }) return;
        if (f.Breaker?.Id == show?.Id && show is not null) return;
        if (f.Breaker is null && show is null) return;
        f.Breaker = show;
        // Up or down is a change the operator made: the screen's transition plays over it.
        f.Cut++;
        // A breaker covers the logo or black too: the operator chose it over them.
        if (show is not null) f.Master = MasterMode.None;
        Touch();
    }

    /// <summary>The breaker on a screen now (null: none).</summary>
    public BreakerShow? BreakerOn(string screenId) => _frames.GetValueOrDefault(screenId)?.Breaker;

    /// <summary>Makes a see-through breaker play over every send to this screen (null: none).</summary>
    public void SetStinger(string screenId, BreakerShow? show)
    {
        if (!_frames.TryGetValue(screenId, out var f) || Screen(screenId) is not { Kind: not ScreenKind.Stage }) return;
        f.Stinger = show;
        Touch();
    }

    /// <summary>
    /// The Live Output operator sent something to this screen (a pin, a take, media, a camera, logo or black):
    /// the breaker comes down, and the screen's transition plays.
    /// </summary>
    public void NoteSend(string screenId)
    {
        if (!_frames.TryGetValue(screenId, out var f)) return;
        f.Breaker = null;
        f.Cut++;
        Touch();
    }

    /// <summary>The breakers library or the media bin changed: shows follow their new settings, deleted ones come down.</summary>
    public void UpdateBreakers(IReadOnlyList<BreakerInfo> library, IReadOnlyList<MediaInfo> bin)
    {
        BreakerShow? Fresh(BreakerShow? show)
        {
            if (show is null) return null;
            var info = library.FirstOrDefault(b => b.Id == show.Breaker.Id);
            var media = info is null ? null : bin.FirstOrDefault(m => m.File == info.File);
            if (info is null || media is null) return null;
            return info == show.Breaker && media == show.Media ? show : show with { Breaker = info, Media = media };
        }
        var changed = false;
        foreach (var f in _frames.Values)
        {
            var b = Fresh(f.Breaker);
            var st = Fresh(f.Stinger);
            if (st is not null && !st.SeeThrough) st = null;
            if (b == f.Breaker && st == f.Stinger) continue;
            f.Breaker = b;
            f.Stinger = st;
            changed = true;
        }
        if (changed) Touch();
    }

    // ---------- Multi-view layouts ----------

    /// <summary>
    /// Puts a layout up on a screen (null: back to one picture). Each box follows its terminal live. Not on the
    /// Stage Monitor. Putting a layout up or changing it is a send: a breaker comes down.
    /// </summary>
    public void SetLayout(string screenId, ScreenLayout? layout)
    {
        if (!_frames.TryGetValue(screenId, out var f) || Screen(screenId) is not { Kind: not ScreenKind.Stage }) return;
        layout = layout?.Clamped();
        if (layout?.Layout.Id == LayoutInfo.FullId) layout = null;
        if (ScreenLayout.Same(layout, f.Layout)) return;
        // A new speed only changes how the next move looks: nothing was sent.
        var speedOnly = layout is not null && f.Layout is not null && ScreenLayout.Same(layout, f.Layout with { TransitionMs = layout.TransitionMs });
        f.Layout = layout;
        if (speedOnly) { Touch(); return; }
        NoteSend(screenId);
        Touch();
    }

    /// <summary>The church's layouts changed: screens showing one of them take its new boxes and look (not a send).</summary>
    public void UpdateLayouts(IReadOnlyList<LayoutInfo> custom)
    {
        var changed = false;
        foreach (var f in _frames.Values)
        {
            if (f.Layout is not { } now || custom.FirstOrDefault(l => l.Id == now.Layout.Id) is not { } info) continue;
            var next = (now with { Layout = info }).Clamped();
            if (ScreenLayout.Same(next, now)) continue;
            f.Layout = next;
            changed = true;
        }
        if (changed) Touch();
    }

    /// <summary>The layout on a screen now (null: none).</summary>
    public ScreenLayout? LayoutOn(string screenId) => _frames.GetValueOrDefault(screenId)?.Layout;

    /// <summary>
    /// The operator sent this terminal to the screen on its own: a layout without it there comes down, so what
    /// was sent is what the audience sees (its box glides back to full screen if it had one).
    /// </summary>
    public void Showing(string screenId, string sourceKey)
    {
        if (!_frames.TryGetValue(screenId, out var f) || f.Layout is not { } layout || layout.Has(sourceKey)) return;
        f.Layout = null;
        Touch();
    }

    /// <summary>A layout in a screen's frame: each box with what its terminal shows now.</summary>
    private ScreenLayout? FilledLayout(ScreenLayout? layout, LookScreen look)
    {
        if (layout is null) return null;
        return layout with
        {
            Slots = layout.Slots.Select(s =>
            {
                if (s.SourceKey is not { } key || _sources.GetValueOrDefault(key) is not { Current: { } content } src) return s with { Item = null };
                var layer = src.Definition.Layer;
                if (!look.Shows(layer)) return s with { Item = null };
                return s with { Item = new LayerItem(layer, key, src.Label, src.Section, content, true, 0) };
            }).ToList(),
        };
    }

    // ---------- Screens ----------

    public void SetScreens(IEnumerable<ScreenInfo> screens)
    {
        _screens.Clear();
        _screens.AddRange(screens.OrderBy(s => s.Order));
        var ids = _screens.Select(s => s.Id).ToHashSet();
        foreach (var id in _frames.Keys.Where(k => !ids.Contains(k)).ToList()) _frames.Remove(id);
        foreach (var s in _screens) _frames.TryAdd(s.Id, new FrameState());
        foreach (var src in _sources.Values)
            foreach (var id in src.Routes.Keys.Where(k => !ids.Contains(k)).ToList())
                src.Routes.Remove(id);
        Touch();
    }

    public ScreenInfo? Screen(string id) => _screens.FirstOrDefault(s => s.Id == id);

    // ---------- Sources ----------

    public SourceState? Source(string key) => _sources.GetValueOrDefault(key);

    public IEnumerable<SourceState> SourceStates => _sources.Values;

    public SourceState RegisterSource(string pcId, string pcName, SectionKind section, string? userName)
    {
        var key = Sections.SourceKey(pcId, section);
        if (!_sources.TryGetValue(key, out var src))
        {
            src = new SourceState { Key = key, PcId = pcId, Section = section };
            _sources[key] = src;
        }
        src.PcName = pcName;
        src.UserName = userName;
        src.Online = true;
        Touch();
        return src;
    }

    /// <summary>
    /// Marks a source offline. Its content stays on screen and its pins are remembered,
    /// so a pulled cable or a restarted terminal never blanks the audience screen.
    /// </summary>
    public void SetOffline(string key)
    {
        if (_sources.TryGetValue(key, out var src) && src.Online)
        {
            src.Online = false;
            Touch();
        }
    }

    /// <summary>Removes a source the operator no longer wants listed. Its content leaves every screen.</summary>
    public void ForgetSource(string key)
    {
        if (!_sources.Remove(key)) return;
        foreach (var f in _frames.Values) f.Items.RemoveAll(i => i.SourceKey == key);
        Touch();
    }

    /// <summary>A terminal sent new content (Enter, arrow key or click). Pinned screens follow at once.</summary>
    public void SetContent(string key, SlideContent? content)
    {
        if (!_sources.TryGetValue(key, out var src)) return;
        src.Current = content;
        // The Minister Timer goes straight to the Stage Monitor the first time it is sent. If the
        // Live Output operator later takes it down there, that choice is kept.
        if (src.Section == SectionKind.MinisterTimer && content is not null)
            foreach (var stage in _screens.Where(s => s.Kind == ScreenKind.Stage))
                src.Routes.TryAdd(stage.Id, RouteState.Live);
        foreach (var (screenId, state) in src.Routes)
        {
            if (state != RouteState.Live) continue;
            if (content is null) RemoveFollowing(screenId, key);
            else Place(screenId, src, content, follows: true);
        }
        Touch();
    }

    // ---------- Routing ----------

    /// <summary>Pin a terminal live on a screen (also used for Bring back).</summary>
    public void Pin(string key, string screenId)
    {
        if (!_sources.TryGetValue(key, out var src) || Screen(screenId) is not { } screen) return;

        if (screen.OneTextSource && src.Definition.IsText)
        {
            foreach (var other in _sources.Values)
            {
                if (other.Key == key || !other.Definition.IsText) continue;
                if (other.Routes.GetValueOrDefault(screenId) == RouteState.Live)
                    other.Routes[screenId] = RouteState.Standby;
            }
            _frames[screenId].Items.RemoveAll(i =>
                i.SourceKey != key && Sections.Get(i.Section).IsText);
        }

        src.Routes[screenId] = RouteState.Live;
        if (src.Current is { } content) Place(screenId, src, content, follows: true);
        Showing(screenId, key);
        NoteSend(screenId);
        Touch();
    }

    /// <summary>Take a terminal down: its content leaves the screen, the pin is remembered.</summary>
    public void TakeDown(string key, string screenId)
    {
        if (!_sources.TryGetValue(key, out var src) || !_frames.ContainsKey(screenId)) return;
        src.Routes[screenId] = RouteState.Standby;
        RemoveFollowing(screenId, key);
        Touch();
    }

    /// <summary>Stop routing a terminal to a screen at all.</summary>
    public void Unroute(string key, string screenId)
    {
        if (!_sources.TryGetValue(key, out var src) || !_frames.ContainsKey(screenId)) return;
        src.Routes.Remove(screenId);
        RemoveFollowing(screenId, key);
        Touch();
    }

    /// <summary>Cue mode: put a terminal's current item on a screen once, without following it.</summary>
    public void Take(string key, string screenId)
    {
        if (!_sources.TryGetValue(key, out var src) || src.Current is null || Screen(screenId) is not { } screen) return;
        if (screen.OneTextSource && src.Definition.IsText)
            _frames[screenId].Items.RemoveAll(i => Sections.Get(i.Section).IsText);
        Place(screenId, src, src.Current, follows: false);
        Showing(screenId, key);
        NoteSend(screenId);
        Touch();
    }

    /// <summary>Show the logo or black over everything. Pressing the same mode again returns to normal.</summary>
    public void ToggleMaster(string screenId, MasterMode mode)
    {
        if (!_frames.TryGetValue(screenId, out var f)) return;
        f.Master = f.Master == mode ? MasterMode.None : mode;
        NoteSend(screenId);
        Touch();
    }

    public void SetMaster(string screenId, MasterMode mode)
    {
        if (!_frames.TryGetValue(screenId, out var f)) return;
        if (f.Master == mode) return;
        f.Master = mode;
        NoteSend(screenId);
        Touch();
    }

    /// <summary>Clear Scripture and Lyrics from a screen. Pins stay; the next change shows again.</summary>
    public void ClearText(string screenId)
    {
        if (!_frames.TryGetValue(screenId, out var f)) return;
        f.Items.RemoveAll(i => Sections.Get(i.Section).IsText);
        Touch();
    }

    /// <summary>Clear one layer (media, camera, lower thirds and notices) from a screen.</summary>
    public void ClearLayer(string screenId, Layer layer)
    {
        if (!_frames.TryGetValue(screenId, out var f)) return;
        f.Items.RemoveAll(i => i.Layer == layer);
        Touch();
    }

    /// <summary>True when any screen still shows something from this source.</summary>
    public bool OnAnyScreen(string sourceKey) => _frames.Values.Any(f => f.Items.Any(i => i.SourceKey == sourceKey));

    /// <summary>Everything off this screen: every layer, props and the message. Pins stay.</summary>
    public void ClearAll(string screenId)
    {
        if (!_frames.TryGetValue(screenId, out var f)) return;
        f.Items.Clear();
        f.Props.Clear();
        f.Message = null;
        f.Layout = null;
        NoteSend(screenId);
        Touch();
    }

    // ---------- Output ----------

    /// <summary>What a screen shows: its layers, minus the ones the current Look leaves out on it.</summary>
    public ScreenFrame Frame(string screenId)
    {
        var f = _frames.GetValueOrDefault(screenId) ?? new FrameState();
        var look = Look.For(screenId);
        return new ScreenFrame(screenId, f.Master,
            f.Items.Where(i => look.Shows(i.Layer)).OrderBy(i => i.Layer).ThenBy(i => i.Sequence).ToList(), Modes.Booth, Modes.Rehearsal,
            f.Props.Count > 0 && look.Shows(Layer.Props) ? f.Props.ToList() : null,
            look.Shows(Layer.Messages) ? f.Message : null,
            look.Text, f.Breaker, f.Stinger, f.Cut, FilledLayout(f.Layout, look));
    }

    /// <summary>Everything on a screen, whatever the Look (for the operator's "On air now").</summary>
    public ScreenFrame FullFrame(string screenId)
    {
        var f = _frames.GetValueOrDefault(screenId) ?? new FrameState();
        return new ScreenFrame(screenId, f.Master, f.Items.OrderBy(i => i.Layer).ThenBy(i => i.Sequence).ToList(), Modes.Booth, Modes.Rehearsal,
            f.Props.Count > 0 ? f.Props.ToList() : null, f.Message, Breaker: f.Breaker, Stinger: f.Stinger, Cut: f.Cut,
            Layout: FilledLayout(f.Layout, new LookScreen(screenId, [])));
    }

    public LiveSnapshot Snapshot(IReadOnlyList<ClientInfo> clients) => new(
        _screens.ToList(),
        _sources.Values
            .OrderBy(s => s.Section).ThenBy(s => s.PcName)
            .Select(s => new SourceInfo(s.Key, s.PcId, s.PcName, s.Section, s.UserName, s.Online, s.Current,
                new Dictionary<string, RouteState>(s.Routes)))
            .ToList(),
        _screens.Select(s => Frame(s.Id)).ToList(),
        clients,
        Version,
        Modes,
        Look: Look.Id == Look.NormalId ? null : Look.Id);

    // ---------- Persistence ----------

    public sealed record SavedSource(string Key, string PcId, string PcName, SectionKind Section, string? UserName,
        SlideContent? Current, Dictionary<string, RouteState> Routes);

    public sealed record SavedFrame(string ScreenId, MasterMode Master, List<LayerItem> Items, List<PropInfo>? Props = null, MessageShow? Message = null,
        BreakerShow? Breaker = null, BreakerShow? Stinger = null, long Cut = 0, ScreenLayout? Layout = null);

    public sealed record Saved(List<SavedSource> Sources, List<SavedFrame> Frames, long Sequence, LiveModes? Modes = null, Look? Look = null);

    public Saved Export() => new(
        _sources.Values.Select(s => new SavedSource(s.Key, s.PcId, s.PcName, s.Section, s.UserName, s.Current,
            new Dictionary<string, RouteState>(s.Routes))).ToList(),
        _frames.Select(kv => new SavedFrame(kv.Key, kv.Value.Master, kv.Value.Items.ToList(), kv.Value.Props.ToList(), kv.Value.Message,
            kv.Value.Breaker, kv.Value.Stinger, kv.Value.Cut, kv.Value.Layout)).ToList(),
        _sequence,
        Modes,
        Look.Id == Look.NormalId ? null : Look);

    /// <summary>Restores routing and on-screen content after a restart. Every source starts offline.</summary>
    public void Import(Saved saved)
    {
        _sources.Clear();
        foreach (var s in saved.Sources)
        {
            var src = new SourceState { Key = s.Key, PcId = s.PcId, Section = s.Section, PcName = s.PcName, UserName = s.UserName, Current = s.Current, Online = s.PcId == LiveOutputPc };
            foreach (var (screen, state) in s.Routes)
                if (_frames.ContainsKey(screen)) src.Routes[screen] = state;
            _sources[s.Key] = src;
        }
        foreach (var f in saved.Frames)
        {
            if (!_frames.TryGetValue(f.ScreenId, out var frame)) continue;
            frame.Master = f.Master;
            frame.Items.Clear();
            frame.Items.AddRange(f.Items);
            frame.Props.Clear();
            if (f.Props is { } props) frame.Props.AddRange(props);
            frame.Message = f.Message;
            frame.Breaker = f.Breaker;
            frame.Stinger = f.Stinger;
            frame.Cut = f.Cut;
            frame.Layout = Screen(f.ScreenId) is { Kind: not ScreenKind.Stage } ? f.Layout?.Clamped() : null;
        }
        _sequence = saved.Sequence;
        Look = saved.Look ?? Look.Normal;
        // Rehearsal mode never survives a restart: a fresh start always reaches the screens.
        Modes = (saved.Modes ?? new LiveModes()) with { Rehearsal = false };
        Touch();
    }

    // ---------- Time ----------

    /// <summary>Something the clock asks the server to do (a countdown reached zero).</summary>
    public sealed record ClockAction(string SourceKey, ZeroAction Action);

    /// <summary>
    /// Runs every second on the Live Output PC: lower thirds hide when their time is up, finished videos
    /// leave the screen (so it returns to what was there before), and countdowns that reach zero report
    /// their action once.
    /// </summary>
    public IReadOnlyList<ClockAction> Tick(DateTime utcNow)
    {
        var actions = new List<ClockAction>();
        foreach (var src in _sources.Values.ToList())
        {
            var c = src.Current;
            if (c is null) continue;
            if (c.LowerThird is { } lt && lt.Expired(utcNow)) SetContent(src.Key, null);
            else if (c.Media is { } m && m.Finished(utcNow)) SetContent(src.Key, null);
            else if (c.Countdown is { Running: true, AtZero: not ZeroAction.None } cd && cd.Remaining(utcNow) <= 0 && !_firedZero.Contains(src.Key + cd.EndsUtc))
            {
                _firedZero.Add(src.Key + cd.EndsUtc);
                actions.Add(new ClockAction(src.Key, cd.AtZero));
            }
        }
        // Items taken as snapshots (not following a source) expire the same way.
        foreach (var f in _frames.Values)
        {
            var removed = f.Items.RemoveAll(i => !i.Follows && (i.Content.LowerThird?.Expired(utcNow) == true || i.Content.Media?.Finished(utcNow) == true));
            if (f.Message?.Expired(utcNow) == true)
            {
                f.Message = null;
                removed++;
            }
            if (removed > 0) Touch();
        }
        return actions;
    }

    private readonly HashSet<string> _firedZero = [];

    /// <summary>Removes one source's content from every screen (pins stay), for example the announcement loop at a countdown's zero.</summary>
    public void ClearSourceEverywhere(SectionKind section)
    {
        foreach (var src in _sources.Values.Where(s => s.Section == section)) SetContent(src.Key, null);
    }

    // ---------- Internals ----------

    private void Place(string screenId, SourceState src, SlideContent content, bool follows)
    {
        if (!_frames.TryGetValue(screenId, out var f)) return;
        var layer = src.Definition.Layer;
        // Scripture, Lyrics and Camera hold one item each: the most recent wins.
        // The overlay layer holds one item per source (a lower third and a countdown can sit together).
        if (layer == Layer.Overlays) f.Items.RemoveAll(i => i.Layer == layer && i.SourceKey == src.Key);
        else f.Items.RemoveAll(i => i.Layer == layer);
        f.Items.Add(new LayerItem(layer, src.Key, src.Label, src.Section, content, follows, ++_sequence));
    }

    private void RemoveFollowing(string screenId, string key)
    {
        if (_frames.TryGetValue(screenId, out var f))
            f.Items.RemoveAll(i => i.SourceKey == key && i.Follows);
    }

    private void Touch() => Version++;
}
