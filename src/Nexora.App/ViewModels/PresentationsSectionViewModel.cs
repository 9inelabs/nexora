using Avalonia.Input;
using Avalonia.Threading;
using Nexora.App.Services;
using Nexora.Core.Bible;
using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.App.ViewModels;

/// <summary>
/// Presentations: make slide decks in NEXORA and present them. The editor works on a copy of the deck and saves it to
/// the Live Output PC a moment after each change (every PC gets it). Presenting sends one slide at a time, like the
/// other sections, so pinning live, routing, layouts, Broadcast and the Stage Monitor all work as they do for lyrics.
/// </summary>
public sealed partial class PresentationsSectionViewModel : SectionBase, IKeyHandler
{
    private const int MaxUndo = 120;
    private readonly List<Deck> _undo = [];
    private readonly List<Deck> _redo = [];
    private string? _lastKey;
    private DateTime _lastEdit;
    private readonly DispatcherTimer _autosave;
    private List<SlideObject> _clipboard = [];
    private DateTime _presentStarted;

    public PresentationsSectionViewModel() : base(SectionKind.Presentations)
    {
        _autosave = new DispatcherTimer(TimeSpan.FromMilliseconds(1200), DispatcherPriority.Background, (_, _) => { _autosave!.Stop(); _ = SaveAsync(); });
        var first = Live.Decks.FirstOrDefault();
        if (first is not null) Open(first);
        S.Bibles.Changed += OnBibles;
        _ = S.LoadBiblesAsync();
    }

    /// <summary>The Bible library finished loading: fill in verses that could not be found before.</summary>
    private void OnBibles() => AppServices.OnUi(() =>
    {
        if (Deck is null || !MayEdit) return;
        var missing = Deck.Slides.Any(s => s.Objects.Any(o => o.Kind == SlideObjectKind.Verse && o.Text.Length == 0 && o.Data.Length > 0));
        if (!missing) return;
        var filled = Deck.Slides.Select(s => s with
        {
            Objects = s.Objects.Select(o => o.Kind == SlideObjectKind.Verse && o.Text.Length == 0 && o.Data.Length > 0 ? FillVerse(o) : o).ToList(),
        }).ToList();
        if (filled.SelectMany(s => s.Objects).Any(o => o.Kind == SlideObjectKind.Verse && o.Text.Length > 0)) Edit(d => d with { Slides = filled });
    });

    // ---------- What the view reads ----------

    /// <summary>The deck, the slides or the objects changed: redraw.</summary>
    public event Action? Changed;

    /// <summary>The selection or the current slide changed (the inspector follows).</summary>
    public event Action? SelectionChanged;

    /// <summary>Editing or presenting; the deck list; what is on screen.</summary>
    public event Action? StateChanged;

    /// <summary>Asks the view to start typing in this text object.</summary>
    public event Action<string>? EditTextRequested;

    public IReadOnlyList<Deck> Library => Live.Decks;
    public Deck? Deck { get; private set; }
    public int SlideIndex { get; private set; }
    public DeckSlide? Slide => Deck is { } d && SlideIndex >= 0 && SlideIndex < d.Slides.Count ? d.Slides[SlideIndex] : null;
    public List<string> Selected { get; } = [];
    public IReadOnlyList<SlideObject> SelectedObjects => Slide?.Objects.Where(o => Selected.Contains(o.Id)).ToList() ?? [];
    public SlideObject? One => SelectedObjects is [var only] ? only : null;
    public bool Dirty { get; private set; }
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public bool Presenting { get; private set; }
    /// <summary>The slide on the screens (-1: none).</summary>
    public int LiveIndex { get; private set; } = -1;
    /// <summary>How many clicks of the live slide's animations have played.</summary>
    public int LiveStep { get; private set; }
    /// <summary>How many clicks the live slide has.</summary>
    public int LiveSteps => Deck is { } d && LiveIndex >= 0 && LiveIndex < d.Slides.Count ? SlideMotion.Steps(d.Slides[LiveIndex]) : 0;
    /// <summary>The next press of Next plays more of this slide rather than moving on.</summary>
    public bool NextIsBuild => LiveIndex >= 0 && LiveStep < LiveSteps;
    public TimeSpan PresentTime => Presenting ? DateTime.UtcNow - _presentStarted : TimeSpan.Zero;
    public DeckTheme Theme => Deck?.Look ?? DeckTheme.Default;
    public double SlideW => Deck?.Width ?? 1920;
    public double SlideH => Deck?.Height ?? 1080;

    /// <summary>The main audience screen's shape, for "fit the slides to the screen".</summary>
    public (double W, double H) ScreenShape
    {
        get
        {
            var screen = Live.Snapshot.Screens.FirstOrDefault(s => s.Kind == ScreenKind.Audience);
            return screen is null ? (1920, 1080) : screen.Canvas();
        }
    }

    public string ScreenName => Live.Snapshot.Screens.FirstOrDefault(s => s.Kind == ScreenKind.Audience)?.Name ?? "Main screen";

    // ---------- Decks ----------

    public void Open(Deck deck)
    {
        FlushSave();
        var same = Deck?.Id == deck.Id;
        Deck = deck;
        SlideIndex = same ? Math.Clamp(SlideIndex, 0, Math.Max(0, deck.Slides.Count - 1)) : 0;
        Selected.Clear();
        _undo.Clear();
        _redo.Clear();
        Dirty = false;
        Changed?.Invoke();
        SelectionChanged?.Invoke();
        StateChanged?.Invoke();
    }

    public void NewDeck(string title, DeckTheme theme)
    {
        if (!MayEdit) return;
        var (w, h) = ScreenShape;
        var deck = Deck.New(string.IsNullOrWhiteSpace(title) ? "New presentation" : title.Trim(), theme, w, h);
        Deck = null;
        Open(deck);
        SlideIndex = 0;
        MarkDirty();
        Changed?.Invoke();
    }

    public async Task DuplicateDeckAsync()
    {
        if (Deck is not { } d || !MayEdit) return;
        FlushSave();
        var copy = d with { Id = Nexora.Core.Model.Deck.NewId(), Title = d.Title + " (copy)", Updated = DateTime.UtcNow };
        Deck = null;
        Open(copy);
        await SaveAsync();
    }

    public async Task DeleteDeckAsync()
    {
        if (Deck is not { } d || Live.Client is not { } c || !MayEdit) return;
        _autosave.Stop();
        Dirty = false;
        await c.SendAsync(new DeleteDeck(d.Id));
        var next = Live.Decks.FirstOrDefault(x => x.Id != d.Id);
        Deck = null;
        if (next is not null) Open(next);
        else { Changed?.Invoke(); SelectionChanged?.Invoke(); StateChanged?.Invoke(); }
    }

    public void Rename(string title)
    {
        if (Deck is null || string.IsNullOrWhiteSpace(title) || title.Trim() == Deck.Title) return;
        Edit(d => d with { Title = title.Trim() }, "title");
    }

    /// <summary>Gives the deck the main screen's shape, moving nothing (objects keep their place as parts of the slide).</summary>
    public void FitToScreen()
    {
        var (w, h) = ScreenShape;
        Edit(d => d with { Width = w, Height = h });
    }

    public void UseTheme(DeckTheme theme, bool recolour)
    {
        Edit(d =>
        {
            var old = d.Look;
            var slides = !recolour ? d.Slides : d.Slides.Select(s => s with
            {
                Background = s.Background is null || s.Background == old.Background ? null : s.Background,
                Objects = s.Objects.Select(o => o with
                {
                    Colour = o.Colour == old.Text ? theme.Text : o.Colour == old.Accent ? theme.Accent : o.Colour,
                    Font = o.Font == old.TitleFont ? theme.TitleFont : o.Font == old.BodyFont ? theme.BodyFont : o.Font,
                    Fill = o.Fill == old.Accent ? theme.Accent : o.Fill,
                }).ToList(),
            }).ToList();
            return d with { Theme = theme, Slides = slides };
        });
    }

    // ---------- Editing with undo ----------

    /// <summary>
    /// Changes the deck. Quick changes with the same key (dragging, typing, a slider) make one undo step.
    /// </summary>
    public void Edit(Func<Deck, Deck> change, string? key = null)
    {
        if (Deck is not { } d || !MayEdit) return;
        var now = DateTime.UtcNow;
        if (key is null || key != _lastKey || now - _lastEdit > TimeSpan.FromSeconds(1.2))
        {
            _undo.Add(d);
            if (_undo.Count > MaxUndo) _undo.RemoveAt(0);
            _redo.Clear();
        }
        _lastKey = key;
        _lastEdit = now;
        Deck = change(d);
        SlideIndex = Math.Clamp(SlideIndex, 0, Math.Max(0, Deck.Slides.Count - 1));
        Selected.RemoveAll(id => Slide?.Objects.All(o => o.Id != id) ?? true);
        MarkDirty();
        Changed?.Invoke();
        SelectionChanged?.Invoke();
    }

    public void EditSlide(Func<DeckSlide, DeckSlide> change, string? key = null)
    {
        var i = SlideIndex;
        Edit(d => i < d.Slides.Count ? d with { Slides = d.Slides.Select((s, n) => n == i ? change(s) : s).ToList() } : d, key);
    }

    /// <summary>Changes every selected object (locked ones too: the lock only stops dragging on the canvas).</summary>
    public void EditSelected(Func<SlideObject, SlideObject> change, string? key = null)
    {
        if (Selected.Count == 0) return;
        var ids = Selected.ToHashSet();
        EditSlide(s => s with { Objects = s.Objects.Select(o => ids.Contains(o.Id) ? change(o) : o).ToList() }, key);
    }

    /// <summary>Puts objects back with new places (from a drag on the canvas).</summary>
    public void Replace(IReadOnlyList<SlideObject> changed, string key)
    {
        var map = changed.ToDictionary(o => o.Id);
        EditSlide(s => s with { Objects = s.Objects.Select(o => map.TryGetValue(o.Id, out var n) ? n : o).ToList() }, key);
    }

    public void Undo()
    {
        if (_undo.Count == 0 || Deck is null) return;
        _redo.Add(Deck);
        Deck = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _lastKey = null;
        AfterHistory();
    }

    public void Redo()
    {
        if (_redo.Count == 0 || Deck is null) return;
        _undo.Add(Deck);
        Deck = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _lastKey = null;
        AfterHistory();
    }

    private void AfterHistory()
    {
        SlideIndex = Math.Clamp(SlideIndex, 0, Math.Max(0, Deck!.Slides.Count - 1));
        Selected.RemoveAll(id => Slide?.Objects.All(o => o.Id != id) ?? true);
        MarkDirty();
        Changed?.Invoke();
        SelectionChanged?.Invoke();
    }

    private void MarkDirty()
    {
        Dirty = true;
        _autosave.Stop();
        _autosave.Start();
        StateChanged?.Invoke();
    }

    private void FlushSave()
    {
        if (!Dirty) return;
        _autosave.Stop();
        _ = SaveAsync();
    }

    public async Task SaveAsync()
    {
        if (Deck is not { } d || Live.Client is not { } c || !MayEdit) return;
        Dirty = false;
        StateChanged?.Invoke();
        try { await c.SendAsync(new SaveDeck(d)); }
        catch (Exception ex)
        {
            Dirty = true;
            Live.RaiseToast("The presentation could not be saved: " + ex.Message, true);
        }
    }

    // ---------- Slides ----------

    public void GoTo(int index)
    {
        if (Deck is null) return;
        SlideIndex = Math.Clamp(index, 0, Math.Max(0, Deck.Slides.Count - 1));
        Selected.Clear();
        Changed?.Invoke();
        SelectionChanged?.Invoke();
    }

    public void AddSlide(string template)
    {
        if (Deck is null) return;
        var slide = DeckTemplates.Make(template, Theme, SlideW, SlideH);
        var at = Math.Min(SlideIndex + 1, Deck.Slides.Count);
        Edit(d => d with { Slides = d.Slides.Take(at).Append(slide).Concat(d.Slides.Skip(at)).ToList() });
        GoTo(at);
    }

    public void DuplicateSlide()
    {
        if (Slide is not { } s) return;
        // New ids, same names: duplicate, move things about, and pick Morph to glide between the two.
        var ids = s.Objects.ToDictionary(o => o.Id, _ => DeckTemplates.NewObjectId());
        var copy = s with
        {
            Id = DeckTemplates.NewSlideId(), Section = "", Objects = s.Objects.Select(o => o with { Id = ids[o.Id] }).ToList(),
            Builds = s.Builds?.Where(b => ids.ContainsKey(b.ObjectId)).Select(b => b with { ObjectId = ids[b.ObjectId] }).ToList(),
        };
        var at = SlideIndex + 1;
        Edit(d => d with { Slides = d.Slides.Take(at).Append(copy).Concat(d.Slides.Skip(at)).ToList() });
        GoTo(at);
    }

    public void DeleteSlide()
    {
        if (Deck is not { Slides.Count: > 1 } || Slide is null) return;
        var i = SlideIndex;
        Edit(d => d with { Slides = d.Slides.Where((_, n) => n != i).ToList() });
        GoTo(Math.Min(i, Deck!.Slides.Count - 1));
    }

    public void MoveSlide(int from, int to)
    {
        if (Deck is null || from == to || from < 0 || from >= Deck.Slides.Count) return;
        to = Math.Clamp(to, 0, Deck.Slides.Count - 1);
        Edit(d =>
        {
            var list = d.Slides.ToList();
            var s = list[from];
            list.RemoveAt(from);
            list.Insert(to, s);
            return d with { Slides = list };
        });
        GoTo(to);
    }

    public void ToggleHidden() => EditSlide(s => s with { Hidden = !s.Hidden });

    // ---------- Objects ----------

    public void Select(string? id, bool add = false)
    {
        if (!add) Selected.Clear();
        if (id is not null && Slide?.Objects.FirstOrDefault(o => o.Id == id) is { } o)
        {
            // A group selects together.
            var ids = o.Group is { } g ? Slide.Objects.Where(x => x.Group == g).Select(x => x.Id).ToList() : [id];
            if (add && Selected.Contains(id)) Selected.RemoveAll(ids.Contains);
            else foreach (var x in ids) if (!Selected.Contains(x)) Selected.Add(x);
        }
        SelectionChanged?.Invoke();
        Changed?.Invoke();
    }

    public void SelectAll()
    {
        Selected.Clear();
        Selected.AddRange(Slide?.Objects.Where(o => !o.Hidden).Select(o => o.Id) ?? []);
        SelectionChanged?.Invoke();
        Changed?.Invoke();
    }

    public void SelectIds(IEnumerable<string> ids)
    {
        Selected.Clear();
        Selected.AddRange(ids);
        SelectionChanged?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>A new object in the middle of the slide, in the deck's colours, selected.</summary>
    public void Insert(SlideObjectKind kind, ShapeKind shape = ShapeKind.Rectangle, string? file = null)
    {
        if (Slide is null) return;
        var t = Theme;
        var portrait = SlideH > SlideW;
        // Sizes are parts of the slide; make squares look square on any shape.
        double Sq(double h) => h * SlideH / SlideW;
        var id = DeckTemplates.NewObjectId();
        var n = Slide.Objects.Count(o => o.Kind == kind) + 1;
        SlideObject o = kind switch
        {
            SlideObjectKind.Text => new(id, kind, "text " + n, 0.2, 0.4, 0.6, 0.16, Text: "Type here", Font: t.BodyFont, FontSize: 64, Colour: t.Text),
            SlideObjectKind.Shape => new(id, kind, shape.ToString().ToLowerInvariant() + " " + n, 0.5 - Sq(0.3) / 2, 0.35, Sq(0.3), 0.3, Shape: shape, Fill: t.Accent,
                Colour: DeckRendererContrast(t.Accent), Align: "center", VAlign: "middle", Font: t.BodyFont, FontSize: 48, Bold: true),
            SlideObjectKind.Line => new(id, kind, "line " + n, 0.3, 0.5, 0.4, 0, Stroke: t.Accent, StrokeWidth: 8),
            SlideObjectKind.Picture => new(id, kind, "picture " + n, 0.25, 0.2, 0.5, 0.6, File: file),
            SlideObjectKind.Video => new(id, kind, "video " + n, 0.2, 0.2, 0.6, 0.6, File: file),
            SlideObjectKind.Table => new(id, kind, "table " + n, 0.12, 0.25, 0.76, 0.5, Rows: [["Time", "What", "Who"], ["10:00", "Worship", "Band"], ["10:40", "Word", "Pastor"]],
                FontSize: 40, Colour: t.Text, Font: t.BodyFont, Fill: t.Accent, Corner: 12),
            SlideObjectKind.QrCode => new(id, kind, "qr code " + n, 0.5 - Sq(0.4) / 2, 0.3, Sq(0.4), 0.4, Data: "https://", Fill: "#FFFFFF", Colour: "#000000", Corner: 16),
            SlideObjectKind.Clock => new(id, kind, "clock " + n, 0.35, 0.42, 0.3, 0.16, Font: "JetBrains Mono", FontSize: 120, Colour: t.Text, Align: "center", VAlign: "middle"),
            SlideObjectKind.Countdown => new(id, kind, "countdown " + n, 0.3, 0.38, 0.4, 0.24, Data: DateTime.Now.AddMinutes(10).ToString("HH:mm"),
                Font: "JetBrains Mono", FontSize: 180, Colour: t.Accent, Align: "center", VAlign: "middle", Bold: true),
            SlideObjectKind.Verse => new(id, kind, "verse " + n, 0.1, 0.25, 0.8, 0.5, Data: "John 3:16", Font: t.TitleFont, FontSize: 64, Colour: t.Text,
                Align: "center", VAlign: "middle"),
            _ => new(id, SlideObjectKind.Text, "text " + n, 0.2, 0.4, 0.6, 0.16),
        };
        if (portrait && kind is SlideObjectKind.Text or SlideObjectKind.Verse) o = o with { X = 0.08, W = 0.84 };
        if (kind == SlideObjectKind.Verse) o = FillVerse(o);
        EditSlide(s => s with { Objects = s.Objects.Append(o).ToList() });
        SelectIds([o.Id]);
        if (kind == SlideObjectKind.Text) EditTextRequested?.Invoke(o.Id);
    }

    private static string DeckRendererContrast(string hex) => Nexora.App.Controls.DeckRenderer.Contrast(hex);

    public void DeleteSelected()
    {
        if (Selected.Count == 0) return;
        var ids = Selected.ToHashSet();
        EditSlide(s => s with
        {
            Objects = s.Objects.Where(o => !ids.Contains(o.Id)).ToList(),
            Builds = s.Builds?.Where(b => !ids.Contains(b.ObjectId)).ToList(),
        });
        Selected.Clear();
        SelectionChanged?.Invoke();
    }

    public void Copy() => _clipboard = SelectedObjects.ToList();

    public void Cut()
    {
        Copy();
        DeleteSelected();
    }

    public void Paste(double offset = 0.02)
    {
        if (_clipboard.Count == 0 || Slide is null) return;
        var groups = new Dictionary<string, string>();
        var copies = _clipboard.Select(o => o with
        {
            Id = DeckTemplates.NewObjectId(), X = o.X + offset, Y = o.Y + offset, Locked = false,
            Group = o.Group is { } g ? groups.TryGetValue(g, out var ng) ? ng : groups[g] = "g" + Guid.NewGuid().ToString("N")[..8] : null,
        }).ToList();
        EditSlide(s => s with { Objects = s.Objects.Concat(copies).ToList() });
        SelectIds(copies.Select(c => c.Id));
        _clipboard = copies;
    }

    public void Duplicate()
    {
        Copy();
        Paste();
    }

    public enum Order { Front, Forward, Backward, Back }

    public void Arrange(Order how)
    {
        if (Selected.Count == 0) return;
        var ids = Selected.ToHashSet();
        EditSlide(s =>
        {
            var list = s.Objects.ToList();
            var picked = list.Where(o => ids.Contains(o.Id)).ToList();
            switch (how)
            {
                case Order.Front:
                    list.RemoveAll(o => ids.Contains(o.Id));
                    list.AddRange(picked);
                    break;
                case Order.Back:
                    list.RemoveAll(o => ids.Contains(o.Id));
                    list.InsertRange(0, picked);
                    break;
                case Order.Forward:
                    for (var i = list.Count - 2; i >= 0; i--)
                        if (ids.Contains(list[i].Id) && !ids.Contains(list[i + 1].Id)) (list[i], list[i + 1]) = (list[i + 1], list[i]);
                    break;
                case Order.Backward:
                    for (var i = 1; i < list.Count; i++)
                        if (ids.Contains(list[i].Id) && !ids.Contains(list[i - 1].Id)) (list[i], list[i - 1]) = (list[i - 1], list[i]);
                    break;
            }
            return s with { Objects = list };
        });
    }

    public void Align(SlideSnap.AlignTo how) => Replace(SlideSnap.Align(SelectedObjects.Where(o => !o.Locked).ToList(), how), "align");

    public void Distribute(bool across) => Replace(SlideSnap.Distribute(SelectedObjects.Where(o => !o.Locked).ToList(), across), "distribute");

    public void Group()
    {
        if (Selected.Count < 2) return;
        var g = "g" + Guid.NewGuid().ToString("N")[..8];
        EditSelected(o => o with { Group = g });
    }

    public void Ungroup() => EditSelected(o => o with { Group = null });

    /// <summary>Arrow keys on the canvas: a nudge of a pixel's worth, or ten with Shift.</summary>
    public void Nudge(double dx, double dy) =>
        EditSelected(o => o.Locked ? o : o with { X = o.X + dx / SlideW, Y = o.Y + dy / SlideH }, "nudge");

    // ---------- Verses ----------

    /// <summary>Fills a verse object's words from the Bible library on this PC ("John 3:16", or "John 3:16 NKJV").</summary>
    public SlideObject FillVerse(SlideObject o)
    {
        var text = o.Data.Trim();
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var translation = parts.Length > 1 && S.Bibles.Get(parts[^1]) is { } named ? named : null;
        if (translation is not null) text = string.Join(' ', parts[..^1]);
        translation ??= S.Bibles.Get(Live.ScriptureSettings.DefaultTranslation) ?? S.Bibles.All.FirstOrDefault();
        var parsed = ReferenceParser.Parse(text);
        if (parsed.Reference is not { } r || translation is null) return o with { Text = "" };
        var words = r.Verses().Take(40).Select(v => translation.Verse(r.Book.Number, v.Chapter, v.Verse)).Where(v => v is not null).ToList();
        return o with { Text = string.Join(" ", words) };
    }

    public void SetVerse(string reference) => EditSelected(o => o.Kind == SlideObjectKind.Verse ? FillVerse(o with { Data = reference }) : o, "verse");

    // ---------- Pictures and video ----------

    public async Task<string?> UploadPictureAsync(string path)
    {
        if (Live.Client is not { } c) return null;
        var name = await c.UploadAsync("media", Path.GetFileName(path), path);
        var local = Path.Combine(Nexora.Core.Config.AppPaths.MediaDir, name);
        if (!File.Exists(local)) File.Copy(path, local, overwrite: true);
        return name;
    }

    public IReadOnlyList<MediaInfo> BinVideos => (Live.Library?.MediaBin ?? []).Where(m => m.Kind == MediaKind.Video).ToList();
    public IReadOnlyList<MediaInfo> BinPictures => (Live.Library?.MediaBin ?? []).Where(m => m.Kind == MediaKind.Image).ToList();

    // ---------- Presenting ----------

    public PresentationShow? ShowFor(int index, int step = 0, bool animate = true, DeckSlide? before = null, int fromStep = -1)
    {
        if (Deck is not { } d || index < 0 || index >= d.Slides.Count) return null;
        var next = d.NextShown(index);
        var slide = d.Slides[index];
        var steps = SlideMotion.Steps(slide);
        return new PresentationShow(d.Id, d.Title, d.Width, d.Height, slide, index, d.Slides.Count, d.Look,
            next >= 0 ? d.Slides[next] : null, slide.Notes,
            Step: Math.Clamp(step, 0, steps), Steps: steps, Animate: animate, Before: before, FromStep: fromStep);
    }

    public ScreenFrame? PreviewFor(int index) =>
        ShowFor(index, animate: false) is { } show ? PreviewOf(ContentFor(show), Layer.Overlays) : null;

    private static SlideContent ContentFor(PresentationShow show) =>
        new(show.Slide.Title, show.DeckTitle, $"Slide {show.Index + 1}", Next: show.Next?.Title, Presentation: show);

    /// <summary>
    /// Puts a slide on the screens. Moving to another slide plays its transition (from the slide on screen) and the
    /// animations that start by themselves; <paramref name="step"/> &gt; 0 shows that many clicks already played.
    /// </summary>
    public async Task SendSlideAsync(int index, int step = 0, bool animate = true)
    {
        if (Deck is not { } d) return;
        var onScreen = LiveIndex >= 0 && Showing && LiveIndex < d.Slides.Count;
        var sameSlide = onScreen && LiveIndex == index;
        var before = onScreen && !sameSlide ? d.Slides[LiveIndex] : null;
        var fromStep = sameSlide && animate && step > LiveStep ? LiveStep : -1;
        if (sameSlide && fromStep < 0 && animate && step == LiveStep) before = d.Slides[LiveIndex]; // sent again: play it in again
        if (ShowFor(index, step, animate, before, fromStep) is not { } show) return;
        LiveIndex = index;
        LiveStep = show.Step;
        await SendAsync(ContentFor(show));
        StateChanged?.Invoke();
    }

    /// <summary>Sends the slide being edited.</summary>
    public Task ShowThisAsync() => SendSlideAsync(SlideIndex);

    public void StartPresenting(bool fromStart)
    {
        if (Deck is null) return;
        FlushSave();
        Presenting = true;
        _presentStarted = DateTime.UtcNow;
        var start = fromStart ? (Deck.Slides.Count > 0 && Deck.Slides[0].Hidden ? Deck.NextShown(0) : 0) : SlideIndex;
        if (start < 0) start = SlideIndex;
        SlideIndex = start;
        StateChanged?.Invoke();
        Changed?.Invoke();
        _ = SendSlideAsync(start);
    }

    public void StopPresenting()
    {
        Presenting = false;
        StateChanged?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>
    /// Next (+1) or back (-1). Next plays the live slide's next click of animations before it moves on; back undoes a
    /// click, or goes to the slide before with all its animations done, straight away.
    /// </summary>
    public async Task StepAsync(int step)
    {
        if (Deck is null) return;
        var live = LiveIndex >= 0 && Showing;
        var from = live ? LiveIndex : SlideIndex;
        if (live && step > 0 && LiveStep < LiveSteps)
        {
            await SendSlideAsync(from, LiveStep + 1);
            return;
        }
        if (live && step < 0 && LiveStep > 0)
        {
            await SendSlideAsync(from, LiveStep - 1, animate: false);
            return;
        }
        var to = Deck.NextShown(from, step);
        if (to < 0) return;
        SlideIndex = to;
        Selected.Clear();
        Changed?.Invoke();
        SelectionChanged?.Invoke();
        if (step > 0) await SendSlideAsync(to);
        else await SendSlideAsync(to, SlideMotion.Steps(Deck.Slides[to]), animate: false);
    }

    public async Task TakeDownAsync()
    {
        LiveIndex = -1;
        LiveStep = 0;
        await ClearAsync();
        StateChanged?.Invoke();
    }

    protected override void ShowingChanged()
    {
        if (!Showing) { LiveIndex = -1; LiveStep = 0; }
        StateChanged?.Invoke();
    }

    public bool TextFocused { get; set; }

    public bool HandleKey(Key key, KeyModifiers mods)
    {
        if (TextFocused) return false;
        var ctrl = mods.HasFlag(KeyModifiers.Control);
        if (Presenting)
        {
            switch (key)
            {
                case Key.Right or Key.Down or Key.PageDown or Key.Space or Key.Enter: _ = StepAsync(1); return true;
                case Key.Left or Key.Up or Key.PageUp or Key.Back: _ = StepAsync(-1); return true;
                case Key.Home: _ = SendSlideAsync(Deck?.NextShown(-1) ?? 0); return true;
                case Key.Escape: StopPresenting(); return true;
                case Key.B or Key.OemPeriod: _ = TakeDownAsync(); return true;
            }
            return false;
        }
        if (ctrl)
        {
            switch (key)
            {
                case Key.Z when mods.HasFlag(KeyModifiers.Shift): Redo(); return true;
                case Key.Z: Undo(); return true;
                case Key.Y: Redo(); return true;
                case Key.C: Copy(); return true;
                case Key.X: Cut(); return true;
                case Key.V: Paste(); return true;
                case Key.D: Duplicate(); return true;
                case Key.A: SelectAll(); return true;
                case Key.G when mods.HasFlag(KeyModifiers.Shift): Ungroup(); return true;
                case Key.G: Group(); return true;
                case Key.S: _ = SaveAsync(); return true;
                case Key.M: AddSlide("Title and words"); return true;
            }
            return false;
        }
        var big = mods.HasFlag(KeyModifiers.Shift) ? 10 : 1;
        switch (key)
        {
            case Key.Delete or Key.Back when Selected.Count > 0: DeleteSelected(); return true;
            case Key.Left when Selected.Count > 0: Nudge(-big, 0); return true;
            case Key.Right when Selected.Count > 0: Nudge(big, 0); return true;
            case Key.Up when Selected.Count > 0: Nudge(0, -big); return true;
            case Key.Down when Selected.Count > 0: Nudge(0, big); return true;
            case Key.Escape when Selected.Count > 0: Select(null); return true;
            case Key.PageDown: GoTo(SlideIndex + 1); return true;
            case Key.PageUp: GoTo(SlideIndex - 1); return true;
            case Key.F5: StartPresenting(!mods.HasFlag(KeyModifiers.Shift)); return true;
            case Key.Enter when Selected.Count == 0: _ = ShowThisAsync(); return true;
            case Key.Enter when One is { HasWords: true } o: EditTextRequested?.Invoke(o.Id); return true;
        }
        return false;
    }

    protected override void OnLive(string? property)
    {
        if (property != nameof(Live.Library)) return;
        // Someone else saved this deck: take theirs unless this PC has changes waiting.
        if (Deck is { } d && !Dirty && Live.Decks.FirstOrDefault(x => x.Id == d.Id) is { } fresh && fresh.Updated > d.Updated && fresh.UpdatedBy != Live.User?.Name)
        {
            Deck = fresh;
            SlideIndex = Math.Clamp(SlideIndex, 0, Math.Max(0, fresh.Slides.Count - 1));
            Selected.RemoveAll(id => Slide?.Objects.All(o => o.Id != id) ?? true);
            Changed?.Invoke();
            SelectionChanged?.Invoke();
        }
        if (Deck is null && Live.Decks.FirstOrDefault() is { } first) Open(first);
        StateChanged?.Invoke();
    }

    public override void OnLeave()
    {
        S.Bibles.Changed -= OnBibles;
        FlushSave();
        base.OnLeave();
    }
}
