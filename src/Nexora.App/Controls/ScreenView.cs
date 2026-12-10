using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Nexora.App.Services;
using Nexora.Core.Config;
using Nexora.Core.Model;

namespace Nexora.App.Controls;

/// <summary>
/// Draws one output screen. The same control is used for the audience screen, the Stage Monitor, the
/// Broadcast picture and every preview, so a preview always looks exactly like the screen.
/// Everything is laid out on a fixed 1920×1080 canvas and scaled.
/// </summary>
public sealed partial class ScreenView : UserControl
{
    public static readonly StyledProperty<ScreenFrame?> FrameProperty =
        AvaloniaProperty.Register<ScreenView, ScreenFrame?>(nameof(Frame));

    public static readonly StyledProperty<ScreenKind> KindProperty =
        AvaloniaProperty.Register<ScreenView, ScreenKind>(nameof(Kind));

    public static readonly StyledProperty<Branding?> BrandingProperty =
        AvaloniaProperty.Register<ScreenView, Branding?>(nameof(Branding));

    public static readonly StyledProperty<bool> AnimateProperty =
        AvaloniaProperty.Register<ScreenView, bool>(nameof(Animate), true);

    public static readonly StyledProperty<string?> ScreenNameProperty =
        AvaloniaProperty.Register<ScreenView, string?>(nameof(ScreenName));

    /// <summary>Show the safe-area and text-box guides (theme editing previews only).</summary>
    public static readonly StyledProperty<bool> ShowGuidesProperty =
        AvaloniaProperty.Register<ScreenView, bool>(nameof(ShowGuides));

    /// <summary>Play videos and cameras for real. Only the output windows do; previews show a still.</summary>
    public static readonly StyledProperty<bool> LiveVideoProperty =
        AvaloniaProperty.Register<ScreenView, bool>(nameof(LiveVideo));

    /// <summary>A real output window (not a preview): in Rehearsal mode the audience sees only the logo.</summary>
    public static readonly StyledProperty<bool> IsOutputProperty =
        AvaloniaProperty.Register<ScreenView, bool>(nameof(IsOutput));

    public static readonly StyledProperty<StageLayout?> StageLayoutProperty =
        AvaloniaProperty.Register<ScreenView, StageLayout?>(nameof(StageLayout));

    /// <summary>Camera only, without words (the "clean" recording).</summary>
    public static readonly StyledProperty<bool> CleanProperty =
        AvaloniaProperty.Register<ScreenView, bool>(nameof(Clean));

    /// <summary>This screen's own shape (an output window sets it from its screen's settings). Empty: follow the screen list.</summary>
    public static readonly StyledProperty<Size> ShapeProperty =
        AvaloniaProperty.Register<ScreenView, Size>(nameof(Shape));

    /// <summary>Shows the test pattern instead of the content.</summary>
    public static readonly StyledProperty<bool> TestPatternProperty =
        AvaloniaProperty.Register<ScreenView, bool>(nameof(TestPattern));

    public static readonly StyledProperty<bool> StretchToFillProperty =
        AvaloniaProperty.Register<ScreenView, bool>(nameof(StretchToFill));

    public bool StretchToFill { get => GetValue(StretchToFillProperty); set => SetValue(StretchToFillProperty, value); }

    public Size Shape { get => GetValue(ShapeProperty); set => SetValue(ShapeProperty, value); }
    public bool TestPattern { get => GetValue(TestPatternProperty); set => SetValue(TestPatternProperty, value); }

    /// <summary>The canvas this view lays out on: the recording is always 16:9; otherwise its own or its screen's shape.</summary>
    public (double W, double H) CanvasFor()
    {
        if (Kind == ScreenKind.Broadcast) return (1920, 1080);
        if (Shape.Width > 0 && Shape.Height > 0) return (Shape.Width, Shape.Height);
        return Kind == ScreenKind.Stage ? CanvasSize.Stage : CanvasSize.Audience;
    }

    public ScreenFrame? Frame { get => GetValue(FrameProperty); set => SetValue(FrameProperty, value); }
    public ScreenKind Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public Branding? Branding { get => GetValue(BrandingProperty); set => SetValue(BrandingProperty, value); }
    public bool Animate { get => GetValue(AnimateProperty); set => SetValue(AnimateProperty, value); }
    public string? ScreenName { get => GetValue(ScreenNameProperty); set => SetValue(ScreenNameProperty, value); }
    public bool ShowGuides { get => GetValue(ShowGuidesProperty); set => SetValue(ShowGuidesProperty, value); }
    public bool LiveVideo { get => GetValue(LiveVideoProperty); set => SetValue(LiveVideoProperty, value); }
    public bool IsOutput { get => GetValue(IsOutputProperty); set => SetValue(IsOutputProperty, value); }
    public StageLayout? StageLayout { get => GetValue(StageLayoutProperty); set => SetValue(StageLayoutProperty, value); }
    public bool Clean { get => GetValue(CleanProperty); set => SetValue(CleanProperty, value); }

    public static double W => CanvasSize.W;
    public static double H => CanvasSize.H;
    private static readonly IBrush OutputBlack = new SolidColorBrush(Color.Parse("#0C0C0E"));
    private static readonly IBrush OutputAccent = new SolidColorBrush(Color.Parse("#E9C77E"));
    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#8A8D94"));
    private static readonly IBrush Panel2 = new SolidColorBrush(Color.Parse("#17181C"));
    private static readonly FontFamily Ui = new("avares://Nexora.UI/Assets/Fonts#Manrope");
    private static readonly FontFamily Display = new("avares://Nexora.UI/Assets/Fonts#Sora");
    private static readonly FontFamily Mono = new("avares://Nexora.UI/Assets/Fonts#JetBrains Mono");

    private readonly Panel _canvas;
    private readonly Viewbox _box;
    private string _signature = "";
    private ScreenFrame? _shown;
    private TextBlock? _clock;
    private DispatcherTimer? _ticker;
    private readonly List<OverlayRenderer.CountdownParts> _countdowns = [];
    private readonly List<MinisterRenderer.Parts> _ministers = [];
    private readonly List<Action> _releases = [];
    private int _announcementIndex = -1;
    private readonly List<(TextBlock Text, MediaPlay Play)> _mediaLeft = [];
    private readonly List<(TextBlock Text, MessageShow Show)> _messages = [];
    private CancellationTokenSource? _tickerRun;

    /// <summary>This screen's mask: a picture from the media bin drawn over everything (null: none).</summary>
    public static readonly StyledProperty<string?> MaskProperty =
        AvaloniaProperty.Register<ScreenView, string?>(nameof(Mask));

    public string? Mask
    {
        get => GetValue(MaskProperty);
        set => SetValue(MaskProperty, value);
    }

    private static string? _logoKey;
    private static Bitmap? _logo;

    public ScreenView()
    {
        _canvas = new Panel { Width = 1920, Height = 1080, Background = OutputBlack, ClipToBounds = true };
        _canvas.Children.Add(_layoutLayer);
        _canvas.Children.Add(_breakerLayer);
        Content = _box = new Viewbox { Stretch = Stretch.Uniform, Child = _canvas };
        ClipToBounds = true;
    }

    /// <summary>The 1920×1080 canvas itself (the recorder draws it into frames).</summary>
    public Control Canvas => _canvas;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FrameProperty) OnFrame();
        else if (change.Property == KindProperty || change.Property == BrandingProperty ||
            change.Property == ScreenNameProperty || change.Property == StageLayoutProperty || change.Property == CleanProperty ||
            change.Property == IsOutputProperty || change.Property == ShapeProperty || change.Property == TestPatternProperty || change.Property == MaskProperty)
            Rebuild();
        else if (change.Property == StretchToFillProperty) _box.Stretch = StretchToFill ? Stretch.Fill : Stretch.Uniform;
        else if (change.Property == ShowGuidesProperty || change.Property == LiveVideoProperty)
        {
            _signature = "";
            Rebuild();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _ticker = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Tick());
        _ticker.Start();
        Rebuild();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _ticker?.Stop();
        _ticker = null;
        _tickerRun?.Cancel();
        _tickerRun = null;
        ReleaseVideo();
        DropBreakers();
        DropLayout();
        _layoutHolding = false;
        _signature = "";
    }

    private void Tick()
    {
        var (cw, ch) = CanvasFor();
        using var scope = CanvasSize.Use(cw, ch);
        var now = DateTime.UtcNow;
        if (_clock is not null) _clock.Text = ClockText(DateTime.Now);
        foreach (var c in _countdowns) OverlayRenderer.Update(c, now);
        foreach (var m in _ministers) m.Update(now);
        foreach (var (text, play) in _mediaLeft) text.Text = MediaTimeText(play, now);
        foreach (var (text, show) in _messages) text.Text = show.TextAt(now);
        if (_breakerMsg is { } bm) bm.Text.Text = bm.Show.TextAt(now);
        TickLayout();
        // An announcement loop moves on by itself.
        if (_announcementIndex >= 0 && CurrentAnnouncement(Frame) is { } a && a.Current(now).Index != _announcementIndex) Rebuild();
    }

    private string ClockText(DateTime local) => (StageLayout ?? StageLayout.Default).Use24Hour ? local.ToString("HH:mm") : local.ToString("h:mm tt");

    private void ReleaseVideo()
    {
        foreach (var r in _releases) r();
        _releases.Clear();
    }

    // ---------- Building ----------

    private void Rebuild()
    {
        // A transition is covering the screen (or the boxes are gliding back to one picture): the change shows when it is done.
        if (_stingerHolding || _layoutHolding) return;
        // Everything below lays out in this screen's own shape.
        var (cw, ch) = CanvasFor();
        using var scope = CanvasSize.Use(cw, ch);
        if (_canvas.Width != cw || _canvas.Height != ch)
        {
            _canvas.Width = cw;
            _canvas.Height = ch;
            _signature = "";
            DropLayout();
        }
        if (CollapseLayout()) return;
        var before = _shown;
        // A layout coming up takes the pictures into its boxes at once: the boxes do the moving.
        if (WantedLayout() is not null && _layoutShown is null) _cutNext = true;
        RebuildCore();
        _cutNext = false;
        UpdateLayout(before);
        UpdateBreaker();
    }

    private void RebuildCore()
    {
        if (!this.IsAttachedToVisualTree() && _canvas.Children.Count > 2) return;
        // While a layout is up, the pictures and words are in its boxes; the rest is drawn here over them.
        var frame = BaseFrame(Frame);
        var branding = Branding ?? Core.Model.Branding.Default;
        var sig = Signature(frame, branding);
        if (sig == _signature && _canvas.Children.Count > 2) return;
        _signature = sig;
        _clock = null;
        _countdowns.Clear();
        _ministers.Clear();
        _mediaLeft.Clear();
        _messages.Clear();
        _tickerRun?.Cancel();
        _tickerRun = null;
        _announcementIndex = -1;
        var previous = _shown;
        _shown = frame;

        // Hold on to the old pictures until the new ones are acquired, so a shared decoder is never closed and reopened.
        var oldReleases = _releases.ToList();
        _releases.Clear();

        var next = new Panel { Width = W, Height = H };
        if (TestPattern)
        {
            next.Children.Add(TestPatternLayer());
            foreach (var r in oldReleases) r();
            ReplaceContent(next);
            return;
        }
        // Video backgrounds play on the screens and in the previews; one decoder per loop is shared in each
        // program, so a new verse does not restart it and several previews cost no more than one.
        ScriptureRenderer.VideoLoop = LoopLayer;
        try
        {
            if (Kind == ScreenKind.Stage) BuildStage(next, frame, branding);
            else if (IsOutput && frame?.Rehearsal == true && Kind == ScreenKind.Audience) next.Children.Add(LogoScreen(branding));
            else BuildAudience(next, frame, branding, Kind == ScreenKind.Broadcast);
        }
        finally { ScriptureRenderer.VideoLoop = null; }

        // The mask goes over everything (black where the wall has no pixels, a frame, a shape).
        if (Mask is { Length: > 0 } mask && PictureOf(mask) is { } maskBmp)
            next.Children.Add(new Image { Source = maskBmp, Stretch = Stretch.Fill, Width = W, Height = H, IsHitTestVisible = false });

        // The church logo in the corner of the recording and stream.
        if (Kind == ScreenKind.Broadcast && branding.CornerWatermark && !Clean && frame?.Master != MasterMode.Black && LogoBitmap(branding) is { } mark)
            next.Children.Add(new Image
            {
                Source = mark, Width = 150, Height = 84, Opacity = 0.7, Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 48, 56, 0),
            });

        foreach (var r in oldReleases) r();

        var old = _canvas.Children.Where(c => c != _breakerLayer && c != _layoutLayer).ToList();
        var (kind, ms, fadeOldOnly) = TransitionFor(previous, frame);
        var cutNow = _cutNext;
        _cutNext = false;
        if (!Animate || old.Count == 0 || kind == TransitionKind.Cut || ms < 20 || cutNow)
        {
            ReplaceContent(next);
            return;
        }

        var duration = TimeSpan.FromMilliseconds(ms);
        var ease = new CubicEaseOut();
        if (fadeOldOnly)
        {
            // Lyrics animate their own words in: the new slide sits underneath and the old one fades away.
            _canvas.Children.Insert(_canvas.Children.IndexOf(_layoutLayer) + 1, next);
            foreach (var o in old)
            {
                o.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = duration, Easing = ease }];
                Dispatcher.UIThread.Post(() => o.Opacity = 0, DispatcherPriority.Render);
            }
        }
        else
        {
            next.Opacity = 0;
            next.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = duration, Easing = ease }];
            if (kind == TransitionKind.Slide)
            {
                var shift = new TranslateTransform(90, 0)
                {
                    Transitions = [new DoubleTransition { Property = TranslateTransform.XProperty, Duration = duration, Easing = ease }],
                };
                next.RenderTransform = shift;
                Dispatcher.UIThread.Post(() => shift.X = 0, DispatcherPriority.Render);
            }
            _canvas.Children.Insert(_canvas.Children.IndexOf(_breakerLayer), next);
            Dispatcher.UIThread.Post(() => next.Opacity = 1, DispatcherPriority.Render);
        }
        DispatcherTimer.RunOnce(() =>
        {
            foreach (var o in old) _canvas.Children.Remove(o);
        }, duration + TimeSpan.FromMilliseconds(60));
    }

    /// <summary>Puts this picture on the canvas in place of the old one, under the breakers.</summary>
    private void ReplaceContent(Control next)
    {
        _canvas.Children.Clear();
        _canvas.Children.Add(_layoutLayer);
        _canvas.Children.Add(next);
        _canvas.Children.Add(_breakerLayer);
    }

    // ---------- Breakers and transitions ----------

    /// <summary>Breakers and transitions sit over everything the screen shows, in the canvas so the recording has them too.</summary>
    private readonly Panel _breakerLayer = new() { IsHitTestVisible = false };
    private BreakerShow? _breakerShown;
    private Control? _breakerEl;
    private Action? _breakerRelease;
    private (double W, double H) _breakerSize;
    private (TextBlock Text, MessageShow Show)? _breakerMsg;
    private Control? _breakerMsgEl;
    private long _cutSeen = -1;
    private bool _stingerHolding;
    private bool _cutNext;

    private void OnFrame()
    {
        var f = Frame;
        if (f is not null && _cutSeen >= 0 && f.Cut != _cutSeen && f.Stinger is { } stinger && LiveVideo && Animate && !Clean
            && Kind != ScreenKind.Stage && this.IsAttachedToVisualTree() && !_stingerHolding)
        {
            _cutSeen = f.Cut;
            PlayStinger(stinger);
            return;
        }
        if (f is not null) _cutSeen = f.Cut;
        Rebuild();
    }

    /// <summary>
    /// Plays the screen's transition over the change: the new picture (and the breaker coming up or down) appears
    /// at once, underneath, when the transition covers the screen.
    /// </summary>
    private void PlayStinger(BreakerShow stinger)
    {
        var (feed, key) = BreakerPlayer.AcquireStinger(stinger);
        var (cw, ch) = CanvasFor();
        var view = new VideoView { Feed = feed, Fill = true, SeeThrough = true, HoldOnLoss = TimeSpan.Zero, Width = cw, Height = ch };
        _breakerLayer.Children.Add(view);
        _stingerHolding = true;
        var duration = stinger.Media.DurationSeconds > 0 ? stinger.Media.DurationSeconds : 2;
        var cover = stinger.Breaker.CoverSeconds(duration);
        DispatcherTimer.RunOnce(() =>
        {
            _stingerHolding = false;
            _cutNext = true;
            _instantBreaker = true;
            Rebuild();
            _instantBreaker = false;
            _cutNext = false;
        }, TimeSpan.FromSeconds(cover));
        DispatcherTimer.RunOnce(() =>
        {
            _breakerLayer.Children.Remove(view);
            VideoFeeds.Release(key);
        }, TimeSpan.FromSeconds(duration + 0.15));
    }

    private bool _instantBreaker;

    /// <summary>The breaker this view should show now: none on the Stage Monitor, the clean recording, or the wall in rehearsal.</summary>
    private BreakerShow? WantedBreaker()
    {
        var f = Frame;
        if (f?.Breaker is not { } b || Kind == ScreenKind.Stage || Clean || TestPattern) return null;
        if (IsOutput && f.Rehearsal && Kind == ScreenKind.Audience) return null;
        return f.Master == MasterMode.None ? b : null;
    }

    /// <summary>Puts the wanted breaker up (fading in) and takes the old one down (fading out), keeping it playing across rebuilds.</summary>
    private void UpdateBreaker()
    {
        var want = WantedBreaker();
        var size = (W, H);
        if (want?.Id == _breakerShown?.Id && size == _breakerSize)
        {
            UpdateBreakerMessage();
            return;
        }
        var instant = _instantBreaker || !Animate || !this.IsAttachedToVisualTree();
        if (_breakerEl is { } old)
        {
            var release = _breakerRelease;
            var outMs = _breakerShown?.Breaker.FadeOutMs ?? 0;
            if (instant || outMs < 20 || want is not null && size == _breakerSize && (want.SeeThrough || want.Breaker.FadeInMs < 20))
            {
                // Another breaker straight over it (or a transition covering the change): no fade, the new one is already on top.
                _breakerLayer.Children.Remove(old);
                release?.Invoke();
            }
            else
            {
                old.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(outMs), Easing = new CubicEaseOut() }];
                Dispatcher.UIThread.Post(() => old.Opacity = 0, DispatcherPriority.Render);
                DispatcherTimer.RunOnce(() =>
                {
                    _breakerLayer.Children.Remove(old);
                    release?.Invoke();
                }, TimeSpan.FromMilliseconds(outMs + 60));
            }
        }
        _breakerShown = want;
        _breakerEl = null;
        _breakerRelease = null;
        _breakerSize = size;
        if (want is not null)
        {
            var el = BreakerElement(want);
            _breakerEl = el;
            // Under any transition that is playing, over the breaker going away.
            var at = _breakerLayer.Children.TakeWhile(c => c is not VideoView && c != _breakerMsgEl).Count();
            _breakerLayer.Children.Insert(at, el);
            if (!instant && want.Breaker.FadeInMs >= 20)
            {
                el.Opacity = 0;
                el.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(want.Breaker.FadeInMs), Easing = new CubicEaseOut() }];
                Dispatcher.UIThread.Post(() => el.Opacity = 1, DispatcherPriority.Render);
            }
        }
        UpdateBreakerMessage();
    }

    private Control BreakerElement(BreakerShow show)
    {
        var root = new Panel { Width = W, Height = H, IsHitTestVisible = false };
        if (LiveVideo)
        {
            var feed = BreakerPlayer.Acquire(show);
            _breakerRelease = () => BreakerPlayer.Release(show);
            root.Children.Add(new VideoView { Feed = feed, Fill = true, SeeThrough = show.SeeThrough, HoldOnLoss = TimeSpan.Zero, Width = W, Height = H });
            if (feed.Problem is { } problem && !show.SeeThrough) root.Children.Add(Caption(problem));
            return root;
        }
        // Previews: its picture, marked as a breaker.
        if (!show.SeeThrough) root.Background = Brushes.Black;
        if (show.Media.Thumbnail is { } th && PictureOf(th) is { } thumb)
            root.Children.Add(new Image { Source = thumb, Stretch = Stretch.UniformToFill, Width = W, Height = H, Opacity = show.SeeThrough ? 0.6 : 1 });
        IBrush tag;
        try { tag = new SolidColorBrush(Color.Parse(show.Breaker.Colour)); }
        catch (FormatException) { tag = OutputAccent; }
        root.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.Parse("#D90C0C0E")),
            BorderBrush = tag, BorderThickness = new Thickness(0, 0, 0, 8),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(40, 22),
            Margin = new Thickness(0, 0, 0, 80),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Child = new TextBlock { Text = "BREAKER  ·  " + show.Breaker.Name, FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = 44, Foreground = Brushes.White },
        });
        return root;
    }

    /// <summary>An audience message stays readable over a breaker ("Parent of child 12" cannot wait).</summary>
    private void UpdateBreakerMessage()
    {
        var msg = _breakerShown is not null && !Clean ? Frame?.Message : null;
        if (msg is not null && msg.Expired(DateTime.UtcNow)) msg = null;
        if (msg == _breakerMsg?.Show && _breakerMsgEl is not null == msg is not null) return;
        if (_breakerMsgEl is not null) _breakerLayer.Children.Remove(_breakerMsgEl);
        _breakerMsgEl = null;
        _breakerMsg = null;
        if (msg is null) return;
        var text = new TextBlock
        {
            Text = msg.TextAt(DateTime.UtcNow), FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = Math.Min(W, H) * 0.042,
            Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = W * 0.86,
        };
        _breakerMsg = (text, msg);
        _breakerMsgEl = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#E60C0C0E")),
            BorderBrush = OutputAccent, BorderThickness = msg.Place == MessagePlace.Top ? new Thickness(0, 0, 0, 4) : new Thickness(0, 4, 0, 0),
            Padding = new Thickness(40, Math.Min(W, H) * 0.022),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = msg.Place == MessagePlace.Top ? VerticalAlignment.Top : VerticalAlignment.Bottom,
            Child = text,
            IsHitTestVisible = false,
        };
        _breakerLayer.Children.Add(_breakerMsgEl);
    }

    private void DropBreakers()
    {
        _breakerRelease?.Invoke();
        _breakerRelease = null;
        _breakerShown = null;
        _breakerEl = null;
        _breakerMsg = null;
        _breakerMsgEl = null;
        _breakerLayer.Children.Clear();
        _stingerHolding = false;
        _cutSeen = -1;
    }

    /// <summary>How to change from what was shown to what is coming: the newest change decides.</summary>
    private (TransitionKind Kind, int Ms, bool FadeOldOnly) TransitionFor(ScreenFrame? before, ScreenFrame? after)
    {
        var oldItems = before?.Items ?? [];
        var newItems = after?.Items ?? [];
        var oldMedia = oldItems.Select(i => i.Content.Media).FirstOrDefault(m => m is not null);
        var newMedia = newItems.Select(i => i.Content.Media).FirstOrDefault(m => m is not null);
        if (newMedia is not null && newMedia.Id != oldMedia?.Id) return (TransitionKind.Fade, newMedia.FadeInMs, false);
        if (oldMedia is not null && newMedia is null) return (TransitionKind.Fade, oldMedia.FadeOutMs, false);

        var oldCam = oldItems.Select(i => i.Content.Camera).FirstOrDefault(c => c is not null);
        var newCam = newItems.Select(i => i.Content.Camera).FirstOrDefault(c => c is not null);
        if (newCam is not null && oldCam is not null && CameraFeeds.Key(newCam) != CameraFeeds.Key(oldCam))
            return (newCam.Transition, newCam.TransitionMs, false);

        var changed = newItems.Where(i => !oldItems.Any(o => o.Sequence == i.Sequence && o.SourceKey == i.SourceKey)).OrderByDescending(i => i.Sequence).FirstOrDefault();
        if (Kind != ScreenKind.Stage && changed?.Content.Lyrics is { } ly)
            return ly.Animation == LyricAnimation.Cut ? (TransitionKind.Cut, 0, false) : (TransitionKind.Fade, Math.Clamp(ly.AnimationMs / 2, 120, 400), true);
        if (Kind != ScreenKind.Stage && changed?.Content.Announcement is { } an) return (an.Transition, 500, false);
        if (Kind != ScreenKind.Stage && changed?.Content.Presentation is { } pres)
            // From one slide to the next the slide plays its own transition; only coming up from something else fades.
            return oldItems.Any(i => i.Content.Presentation?.DeckId == pres.DeckId) ? (TransitionKind.Cut, 0, false) : (TransitionKind.Fade, 300, false);
        if (Kind != ScreenKind.Stage && changed?.Content.LowerThird is not null) return (TransitionKind.Cut, 0, false); // it animates itself
        var theme = Kind == ScreenKind.Audience ? newItems.LastOrDefault(i => i.Content.Scripture is not null)?.Content.Scripture?.Theme : null;
        return (theme?.Transition ?? TransitionKind.Fade, Math.Clamp(theme?.TransitionMs ?? 220, 0, 3000), false);
    }

    private string Signature(ScreenFrame? f, Branding b)
    {
        var items = f is null ? "" : string.Join("|", f.Items.Select(i => $"{i.Sequence}:{i.Layer}:{i.SourceKey}:{Hash(i.Content)}"));
        var ann = CurrentAnnouncement(f)?.Current(DateTime.UtcNow).Index ?? -1;
        var stage = Kind == ScreenKind.Stage ? $"{StageLayout}/{f?.Booth}" : "";
        return $"{W}x{H}/{TestPattern}/{Kind}/{ScreenName}/{f?.Master}/{f?.Rehearsal}/{IsOutput}/{Clean}/{items}/{ann}/{stage}/{b.ChurchName}/{b.LogoLine}/{b.LogoWhenIdle}/{b.CornerWatermark}/{b.LogoPngBase64?.Length}/{b.LogoPngBase64?.GetHashCode()}/{Mask}/{f?.Text}/{(f?.Props is { } pr ? string.Join(",", pr.Select(x => x.GetHashCode())) : "")}/{f?.Message?.Id}:{f?.Message?.Text}/{(StageLayout?.Boxes is { } bx ? string.Join(",", bx.Select(x => x.GetHashCode())) : "")}";
    }

    private static string Hash(SlideContent c) =>
        System.Text.Json.JsonSerializer.Serialize(c, Nexora.Core.Protocol.Wire.Options).GetHashCode().ToString();

    private static AnnouncementShow? CurrentAnnouncement(ScreenFrame? f) =>
        f?.Items.LastOrDefault(i => i.Content.Announcement is not null)?.Content.Announcement;

    // ---------- Audience and Broadcast ----------

    private void BuildAudience(Panel root, ScreenFrame? frame, Branding branding, bool broadcast, bool inBox = false)
    {
        if (frame?.Master == MasterMode.Black) return;
        if (frame?.Master == MasterMode.Logo)
        {
            root.Children.Add(LogoScreen(branding));
            return;
        }

        var items = frame?.Items ?? [];
        if (items.Count == 0)
        {
            if (branding.LogoWhenIdle && !broadcast && !inBox && WantedLayout() is null) root.Children.Add(LogoScreen(branding));
            AddPropsAndMessage(root, frame);
            return;
        }
        // The Look decides how words are drawn here: the screen's own way, a lower third, or full.
        var lowerText = broadcast ? frame?.Text != TextLook.Full : frame?.Text == TextLook.LowerThird;
        var now = DateTime.UtcNow;

        // Camera, then media, then words, then overlays.
        var cam = items.LastOrDefault(i => i.Layer == Layer.Camera);
        if (cam is not null) root.Children.Add(CameraLayer(cam.Content));

        var media = items.LastOrDefault(i => i.Content.Media is not null)?.Content.Media;
        if (media is not null) root.Children.Add(MediaLayer(media, now));
        if (Clean) return;

        var hasPicture = cam is not null || media is { Media.Kind: not MediaKind.Audio };
        var holdText = media is { Media.Kind: MediaKind.Video or MediaKind.Stream, ShowText: false };

        foreach (var i in items.Where(i => i.Layer is Layer.Scripture or Layer.Lyrics))
        {
            if (holdText) break;
            var c = i.Content;
            if (c.Logo) root.Children.Add(LogoScreen(branding));
            else if (c.Scripture is { } sc)
            {
                var slide = lowerText ? sc with { Theme = LyricRenderer.AsLowerThird(sc.Theme) } : sc;
                root.Children.Add(ScriptureRenderer.Build(slide, hasPicture || lowerText, ShowGuides));
            }
            else if (c.Lyrics is { } ly) root.Children.Add(LyricRenderer.Build(ly, hasPicture, lowerText, Animate));
            else if (!c.IsBlank && c.Text.Length > 0) root.Children.Add(PlainText(i, hasPicture || lowerText));
        }

        // Overlays: announcements (full screen), then countdowns, then lower thirds on top.
        var overlays = items.Where(i => i.Layer == Layer.Overlays).ToList();
        // A presentation slide covers the screen (fitted whole; its background fills the rest).
        var pres = overlays.LastOrDefault(i => i.Content.Presentation is not null)?.Content.Presentation;
        if (pres is not null) root.Children.Add(DeckRenderer.OnScreen(pres, W, H, LiveVideo || IsOutput));
        var ann = overlays.LastOrDefault(i => i.Content.Announcement is not null)?.Content.Announcement;
        if (ann is not null && ann.Current(now) is ({ } index, { } annSlide))
        {
            _announcementIndex = index;
            root.Children.Add(OverlayRenderer.Announcement(annSlide, ann.Theme));
        }
        foreach (var o in overlays)
        {
            if (o.Content.Countdown is { } cd)
            {
                switch (cd.AudienceLook)
                {
                    case CountdownLook.FullScreen when !broadcast:
                    {
                        var p = OverlayRenderer.CountdownFull(cd, now, branding);
                        _countdowns.Add(p);
                        root.Children.Add(p.Root);
                        break;
                    }
                    case CountdownLook.Badge:
                    case CountdownLook.FullScreen:
                    {
                        var p = OverlayRenderer.CountdownBadge(cd, now);
                        _countdowns.Add(p);
                        root.Children.Add(p.Root);
                        break;
                    }
                }
            }
            else if (o.Content.Countdown is null && o.Section == SectionKind.Countdown && o.Content.Points is null && o.Content.Text.Length > 0)
                root.Children.Add(OverlayRenderer.CountdownBadge(new CountdownShow(o.Content.Caption ?? "Countdown", CountdownMode.Duration, false, 0, null, 0, false, CountdownLook.Badge, ZeroAction.None), now).Root);
        }
        var lowers = overlays.Where(i => i.Content.LowerThird is not null && !i.Content.LowerThird.Expired(now)).ToList();
        if (lowers.Count > 0)
        {
            var lt = lowers[^1].Content.LowerThird!;
            root.Children.Add(OverlayRenderer.LowerThird(lt, Animate));
        }
        else
        {
            // A caption sent without a style (older terminals): the house bar.
            var plain = overlays.LastOrDefault(i => i.Section == SectionKind.LowerThirds && i.Content.LowerThird is null && i.Content.Text.Length > 0);
            if (plain is not null)
                root.Children.Add(OverlayRenderer.LowerThird(new LowerThirdShow(plain.Content.Text, plain.Content.Caption ?? "", null,
                    LowerThirdStyle.Bar, "#E9C77E", OverlayAnimation.Fade, 0, now), false));
        }
        AddPropsAndMessage(root, frame);
    }

    /// <summary>A bar along the bottom with the words scrolling right to left, over and over.</summary>
    private Control Ticker(TextBlock text)
    {
        text.TextWrapping = TextWrapping.NoWrap;
        text.MaxWidth = double.PositiveInfinity;
        var size = text.FontSize;
        var band = new Canvas { Height = size * 1.9, ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Stretch };
        Avalonia.Controls.Canvas.SetTop(text, size * 0.4);
        band.Children.Add(text);
        if (Animate)
        {
            // Words move at a steady reading speed, whatever their length.
            var width = Math.Max(W * 0.5, text.Text!.Length * size * 0.55);
            var seconds = (W + width) / (size * 4.2);
            var anim = new Avalonia.Animation.Animation
            {
                Duration = TimeSpan.FromSeconds(seconds),
                IterationCount = Avalonia.Animation.IterationCount.Infinite,
                Children =
                {
                    new Avalonia.Animation.KeyFrame { Cue = new Avalonia.Animation.Cue(0), Setters = { new Avalonia.Styling.Setter(Avalonia.Controls.Canvas.LeftProperty, W) } },
                    new Avalonia.Animation.KeyFrame { Cue = new Avalonia.Animation.Cue(1), Setters = { new Avalonia.Styling.Setter(Avalonia.Controls.Canvas.LeftProperty, -width) } },
                },
            };
            _tickerRun?.Cancel();
            _tickerRun = new CancellationTokenSource();
            _ = anim.RunAsync(text, _tickerRun.Token);
        }
        else Avalonia.Controls.Canvas.SetLeft(text, W * 0.04);
        return new Border
        {
            Background = new SolidColorBrush(Color.Parse("#E60C0C0E")),
            BorderBrush = OutputAccent, BorderThickness = new Thickness(0, 4, 0, 0),
            VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Stretch,
            Child = band, IsHitTestVisible = false,
        };
    }

    /// <summary>Props over the slides, then the audience message on top of everything.</summary>
    private void AddPropsAndMessage(Panel root, ScreenFrame? frame)
    {
        if (Clean || frame is null) return;
        foreach (var prop in frame.Props ?? [])
        {
            if (PictureOf(prop.File) is not { } bmp) continue;
            var opacity = Math.Clamp(prop.Opacity, 5, 100) / 100.0;
            if (prop.Place == PropPlace.Full)
            {
                root.Children.Add(new Image { Source = bmp, Stretch = Stretch.Uniform, Width = W, Height = H, Opacity = opacity, IsHitTestVisible = false });
                continue;
            }
            var w = W * Math.Clamp(prop.SizePercent, 3, 100) / 100.0;
            var margin = Math.Min(W, H) * 0.045;
            root.Children.Add(new Image
            {
                Source = bmp, Stretch = Stretch.Uniform, Width = w, MaxHeight = H - 2 * margin, Opacity = opacity, IsHitTestVisible = false,
                HorizontalAlignment = prop.Place is PropPlace.TopLeft or PropPlace.BottomLeft ? HorizontalAlignment.Left
                    : prop.Place == PropPlace.Centre ? HorizontalAlignment.Center : HorizontalAlignment.Right,
                VerticalAlignment = prop.Place is PropPlace.TopLeft or PropPlace.TopRight ? VerticalAlignment.Top
                    : prop.Place == PropPlace.Centre ? VerticalAlignment.Center : VerticalAlignment.Bottom,
                Margin = new Thickness(margin),
            });
        }
        if (frame.Message is { } msg && !msg.Expired(DateTime.UtcNow))
        {
            var text = new TextBlock
            {
                Text = msg.TextAt(DateTime.UtcNow), FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = Math.Min(W, H) * 0.042,
                Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = W * 0.86,
            };
            if (msg.Ticks) _messages.Add((text, msg));
            if (msg.Place == MessagePlace.Ticker)
            {
                root.Children.Add(Ticker(text));
                return;
            }
            root.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.Parse("#E60C0C0E")),
                BorderBrush = OutputAccent, BorderThickness = msg.Place == MessagePlace.Top ? new Thickness(0, 0, 0, 4) : new Thickness(0, 4, 0, 0),
                Padding = new Thickness(40, Math.Min(W, H) * 0.022),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = msg.Place == MessagePlace.Top ? VerticalAlignment.Top : VerticalAlignment.Bottom,
                Child = text,
                IsHitTestVisible = false,
            });
        }
    }

    /// <summary>A pattern to line the picture up on an LED wall: the edges, a grid, the centre and the size.</summary>
    private Control TestPatternLayer()
    {
        var canvas = new Canvas { Width = W, Height = H, Background = OutputBlack };
        var grid = new SolidColorBrush(Color.Parse("#3A3D44"));
        for (double x = 0; x <= W; x += 120)
            canvas.Children.Add(new Avalonia.Controls.Shapes.Line { StartPoint = new Point(x, 0), EndPoint = new Point(x, H), Stroke = grid, StrokeThickness = 2 });
        for (double y = 0; y <= H; y += 120)
            canvas.Children.Add(new Avalonia.Controls.Shapes.Line { StartPoint = new Point(0, y), EndPoint = new Point(W, y), Stroke = grid, StrokeThickness = 2 });
        // Diagonals and a circle: a stretched picture shows as an oval.
        var line = new SolidColorBrush(Color.Parse("#6B6F78"));
        canvas.Children.Add(new Avalonia.Controls.Shapes.Line { StartPoint = new Point(0, 0), EndPoint = new Point(W, H), Stroke = line, StrokeThickness = 2 });
        canvas.Children.Add(new Avalonia.Controls.Shapes.Line { StartPoint = new Point(W, 0), EndPoint = new Point(0, H), Stroke = line, StrokeThickness = 2 });
        var d = Math.Min(W, H) * 0.8;
        var circle = new Avalonia.Controls.Shapes.Ellipse { Width = d, Height = d, Stroke = OutputAccent, StrokeThickness = 6 };
        Avalonia.Controls.Canvas.SetLeft(circle, (W - d) / 2);
        Avalonia.Controls.Canvas.SetTop(circle, (H - d) / 2);
        canvas.Children.Add(circle);
        // Edges: red outside line, so a cut-off edge is easy to see.
        canvas.Children.Add(new Border { Width = W, Height = H, BorderBrush = new SolidColorBrush(Color.Parse("#FF3B3B")), BorderThickness = new Thickness(12) });
        // Colour bars along the bottom.
        string[] bars = ["#FFFFFF", "#FFD400", "#00D8FF", "#00D84A", "#E600E6", "#FF2A2A", "#1E3CFF", "#000000"];
        var barW = (W - 240) / bars.Length;
        for (var i = 0; i < bars.Length; i++)
        {
            var b = new Border { Width = barW, Height = 90, Background = new SolidColorBrush(Color.Parse(bars[i])) };
            Avalonia.Controls.Canvas.SetLeft(b, 120 + i * barW);
            Avalonia.Controls.Canvas.SetTop(b, H - 210);
            canvas.Children.Add(b);
        }
        var label = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#E60C0C0E")), CornerRadius = new CornerRadius(14), Padding = new Thickness(36, 18),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock { Text = (ScreenName ?? "Screen").ToUpperInvariant(), FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = 44, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = W >= H ? $"Shape {W / H:0.##} : 1" : $"Shape 1 : {H / W:0.##}", FontFamily = Mono, FontSize = 32, Foreground = OutputAccent, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = "Red line = the edge of the picture", FontFamily = Ui, FontSize = 26, Foreground = Dim, HorizontalAlignment = HorizontalAlignment.Center },
                },
            },
        };
        return new Panel { Width = W, Height = H, Children = { canvas, new Panel { Children = { label }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } } };
    }

    private Control? LoopLayer(string? file)
    {
        if (BackgroundLoops.PathOf(file) is null)
        {
            AppLog.Write("Background loop not found: " + file);
            return null;
        }
        var feed = BackgroundLoops.Acquire(file!);
        _releases.Add(() => BackgroundLoops.Release(file!));
        if (feed.Problem is { } problem) AppLog.Write($"Background loop {file}: {problem}");
        var panel = new Panel { Width = W, Height = H };
        // The still sits underneath until the first frame arrives.
        if (MediaImages.Get(Path.ChangeExtension(file!, ".jpg")) is { } still)
            panel.Children.Add(new Image { Source = still, Stretch = Stretch.UniformToFill, Width = W, Height = H });
        // Clear until the first frame, so the still shows instead of black while the loop starts (or if it cannot play).
        panel.Children.Add(new VideoView { Feed = feed, Fill = true, Width = W, Height = H, ClearWhenEmpty = true, HoldOnLoss = TimeSpan.Zero });
        return panel;
    }

    private Control CameraLayer(SlideContent c)
    {
        if (c.Camera is { } feed && LiveVideo)
        {
            var f = CameraFeeds.Acquire(feed);
            _releases.Add(() => CameraFeeds.Release(feed));
            return new Panel
            {
                Width = W, Height = H, Background = Brushes.Black,
                Children = { new VideoView { Feed = f, Fill = true, Width = W, Height = H } },
            };
        }
        return CameraStill(c.Camera?.Label ?? c.Text, c.Camera?.Kind);
    }

    private Control MediaLayer(MediaPlay p, DateTime now)
    {
        if (p.Media.Kind == MediaKind.Audio) return SoundLayer(p, now);
        var root = new Panel { Width = W, Height = H, Background = Brushes.Black };
        if (p.Media.Kind == MediaKind.Image)
        {
            var bmp = (SafeName(p.Media.File) ? MediaLook.Coloured(Path.Combine(AppPaths.VideosDir, p.Media.File), p.Media.Adjust) : null) ?? PictureOf(p.Media.File);
            if (bmp is not null) root.Children.Add(MediaLook.Frame(new Image { Source = bmp, Stretch = Stretch.Uniform, Width = W, Height = H }, p.Media.Adjust, W, H));
            return root;
        }
        if (LiveVideo)
        {
            var f = MediaSync.Acquire(p);
            _releases.Add(() => MediaSync.Release(p));
            if (f is VlcFeed vf) vf.SetAdjust(p.Media.Adjust);
            root.Children.Add(MediaLook.Frame(new VideoView { Feed = f, Fill = false, Width = W, Height = H, HoldOnLoss = TimeSpan.Zero }, p.Media.Adjust, W, H));
            // A stream that drops holds its last picture while it reconnects: the audience never sees a message.
            if (f.Problem is { } problem && !p.Media.IsStream) root.Children.Add(Caption(problem));
            return root;
        }
        // Previews: the thumbnail (for a stream, its latest picture) and the time left.
        var still = p.Media.IsStream ? LiveStream.SnapshotName(p.Media.File) : p.Media.Thumbnail;
        if (still is { } th && PictureOf(th) is { } thumb)
            root.Children.Add(MediaLook.Frame(new Image { Source = thumb, Stretch = Stretch.Uniform, Width = W, Height = H, Opacity = 0.85 }, p.Media.IsStream ? null : p.Media.Adjust, W, H));
        var left = new TextBlock { Text = MediaTimeText(p, now), FontFamily = Mono, FontSize = 54, Foreground = Brushes.White };
        _mediaLeft.Add((left, p));
        root.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.Parse("#D90C0C0E")),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(36, 22),
            Margin = new Thickness(0, 0, 0, 80),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Child = new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    new TextBlock { Text = (p.Media.IsStream ? "●  " : "▶  ") + p.Media.Title, FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = 40, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center },
                    new Border { HorizontalAlignment = HorizontalAlignment.Center, Child = left },
                },
            },
        });
        return root;
    }

    /// <summary>Sound only: nothing on the output (the layers below stay), a small note on the previews.</summary>
    private Control SoundLayer(MediaPlay p, DateTime now)
    {
        var root = new Panel { Width = W, Height = H, IsHitTestVisible = false };
        if (LiveVideo)
        {
            MediaSync.Acquire(p);
            _releases.Add(() => MediaSync.Release(p));
            return root;
        }
        var left = new TextBlock { Text = MediaTimeText(p, now), FontFamily = Mono, FontSize = 40, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
        _mediaLeft.Add((left, p));
        root.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.Parse("#D90C0C0E")),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(28, 16),
            Margin = new Thickness(0, 0, 0, 60),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 24,
                Children =
                {
                    new TextBlock { Text = "♪  " + p.Media.Title, FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = 34, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center },
                    left,
                },
            },
        });
        return root;
    }

    private static string MediaTimeText(MediaPlay p, DateTime now)
    {
        if (p.Media.Kind == MediaKind.Image) return "Picture";
        if (p.Media.IsStream) return p.Playing ? "LIVE" : "Paused";
        var state = p.Playing ? "" : "Paused  ";
        return p.Loop ? state + "Looping" : state + "-" + CountdownShow.Format((int)Math.Ceiling(p.Left(now)));
    }

    private static bool SafeName(string file) => !file.Contains('/') && !file.Contains('\\') && !file.Contains("..");

    private static Bitmap? PictureOf(string file)
    {
        if (file.Contains('/') || file.Contains('\\') || file.Contains("..")) return null;
        var path = Path.Combine(AppPaths.VideosDir, file);
        if (!File.Exists(path)) return MediaImages.Get(file);
        return Thumbs.Get(path);
    }

    private static Control Caption(string text) => new Border
    {
        Background = new SolidColorBrush(Color.Parse("#E60C0C0E")),
        CornerRadius = new CornerRadius(14),
        Padding = new Thickness(36, 20),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontFamily = Ui, FontSize = 36, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, MaxWidth = W - 200 },
    };

    private static Control PlainText(LayerItem item, bool compact)
    {
        var sp = new StackPanel
        {
            Spacing = 26, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = compact ? VerticalAlignment.Bottom : VerticalAlignment.Center,
            Margin = compact ? new Thickness(0, 0, 0, 90) : new Thickness(0), MaxWidth = W - 280,
        };
        sp.Children.Add(new TextBlock
        {
            Text = item.Content.Text, FontFamily = Ui, FontWeight = FontWeight.SemiBold,
            FontSize = compact ? 58 : 80, LineHeight = compact ? 74 : 104, Foreground = Brushes.White,
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center,
        });
        if (!string.IsNullOrWhiteSpace(item.Content.Caption))
            sp.Children.Add(new TextBlock
            {
                Text = item.Content.Caption!.ToUpperInvariant(), FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = 30,
                LetterSpacing = 5, Foreground = OutputAccent, HorizontalAlignment = HorizontalAlignment.Center,
            });
        if (!compact) return sp;
        return new Panel
        {
            Children =
            {
                new Border { Background = new SolidColorBrush(Color.Parse("#B30C0C0E")), VerticalAlignment = VerticalAlignment.Bottom, Height = 420 },
                sp,
            },
        };
    }

    /// <summary>What a preview shows in place of a live camera: colour bars with the camera's name.</summary>
    private static Control CameraStill(string label, CameraSourceKind? kind)
    {
        var grid = new Grid();
        string[] bars = ["#5A5A5A", "#5A5A10", "#105A5A", "#105A10", "#5A105A", "#5A1010", "#10105A"];
        foreach (var _ in bars) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (var i = 0; i < bars.Length; i++)
        {
            var r = new Border { Background = new SolidColorBrush(Color.Parse(bars[i])) };
            Grid.SetColumn(r, i);
            grid.Children.Add(r);
        }
        var how = kind switch { CameraSourceKind.Ndi => "NDI", CameraSourceKind.Device => "Capture card", CameraSourceKind.File => "Test video", _ => "Camera" };
        var tag = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#E60C0C0E")),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(40, 22),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 90, 0, 0),
            Child = new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    new TextBlock { Text = how.ToUpperInvariant(), FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = 24, LetterSpacing = 4, Foreground = OutputAccent, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = label, FontFamily = Mono, FontSize = 44, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center },
                },
            },
        };
        Grid.SetColumnSpan(tag, bars.Length);
        grid.Children.Add(tag);
        return grid;
    }

    private static Control LogoScreen(Branding b)
    {
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Spacing = 28 };
        if (LogoBitmap(b) is { } bmp)
        {
            sp.Children.Add(new Image { Source = bmp, MaxHeight = 260, MaxWidth = 700, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center });
        }
        else
        {
            sp.Children.Add(new Border
            {
                Width = 200, Height = 200, CornerRadius = new CornerRadius(44), Background = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = new TextBlock
                {
                    Text = b.Initials, FontFamily = Display, FontWeight = FontWeight.SemiBold, FontSize = 92,
                    Foreground = OutputBlack, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            });
        }
        sp.Children.Add(new TextBlock
        {
            Text = b.ChurchName, FontFamily = Display, FontWeight = FontWeight.Regular, FontSize = 76,
            Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap, MaxWidth = W - 320,
        });
        if (!string.IsNullOrWhiteSpace(b.LogoLine))
            sp.Children.Add(new TextBlock
            {
                Text = b.LogoLine, FontFamily = Ui, FontWeight = FontWeight.Medium, FontSize = 34,
                Foreground = Dim, HorizontalAlignment = HorizontalAlignment.Center,
            });
        return new Panel { Width = W, Height = H, Background = OutputBlack, Children = { sp } };
    }

    public static Bitmap? LogoBitmap(Branding b)
    {
        if (string.IsNullOrEmpty(b.LogoPngBase64)) return null;
        if (_logoKey == b.LogoPngBase64) return _logo;
        try
        {
            using var ms = new MemoryStream(Convert.FromBase64String(b.LogoPngBase64));
            _logo = new Bitmap(ms);
        }
        catch (Exception)
        {
            _logo = null;
        }
        _logoKey = b.LogoPngBase64;
        return _logo;
    }

    // ---------- Stage Monitor: plain, high contrast, readable from the stage ----------

    private void BuildStage(Panel root, ScreenFrame? frame, Branding branding)
    {
        if (frame?.Master == MasterMode.Black) return;
        var layout = StageLayout ?? StageLayout.Default;
        var k = Math.Clamp(layout.TextScale, 0.6, 1.8);
        var now = DateTime.UtcNow;
        var items = frame?.Items ?? [];

        // Media sent to the stage: a video or picture takes the whole screen; sound only plays.
        var media = items.LastOrDefault(i => i.Content.Media is not null)?.Content.Media;
        if (media is not null)
        {
            root.Children.Add(MediaLayer(media, now));
            if (media.Media.Kind != MediaKind.Audio) return;
        }

        // The Minister Timer: the whole screen, or a band across the top with the words underneath.
        var minister = items.LastOrDefault(i => i.Content.Minister is not null)?.Content.Minister;
        if (minister is not null)
        {
            if (minister.Look == MinisterLook.FullScreen)
            {
                var full = MinisterRenderer.FullScreen(minister, layout.Use24Hour, now);
                _ministers.Add(full);
                root.Children.Add(full.Root);
                return;
            }
            var bar = MinisterRenderer.Bar(minister, layout.Use24Hour, now);
            _ministers.Add(bar);
            var outer = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Width = W, Height = H };
            outer.Children.Add(bar.Root);
            var host = new Panel();
            Grid.SetRow(host, 1);
            outer.Children.Add(host);
            root.Children.Add(outer);
            root = host;
        }

        if (layout.Custom)
        {
            BuildStageBoxes(root, frame, layout, branding, k, now);
            return;
        }

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), Margin = new Thickness(80, minister is null ? 54 : 30, 80, 60) };
        root.Children.Add(grid);

        // Top bar: clock, countdown, screen name.
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*") };
        if (layout.Clock)
        {
            _clock = new TextBlock
            {
                Text = ClockText(DateTime.Now), FontFamily = Mono, FontWeight = FontWeight.Medium, FontSize = 72 * k,
                Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center,
            };
            top.Children.Add(_clock);
        }
        var countdown = items.LastOrDefault(i => i.Content.Countdown is not null)?.Content.Countdown;
        if (layout.Countdown && countdown is not null)
        {
            var time = new TextBlock { Text = countdown.Text(now), FontFamily = Mono, FontWeight = FontWeight.Bold, FontSize = 96 * k, Foreground = OutputAccent, HorizontalAlignment = HorizontalAlignment.Center };
            _countdowns.Add(new OverlayRenderer.CountdownParts(time, time, countdown, OutputAccent));
            OverlayRenderer.Update(_countdowns[^1], now);
            var cd = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = countdown.Label.ToUpperInvariant(), FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = 24 * k, LetterSpacing = 3, Foreground = Dim, HorizontalAlignment = HorizontalAlignment.Center },
                    time,
                },
            };
            Grid.SetColumn(cd, 1);
            top.Children.Add(cd);
        }
        var name = new TextBlock
        {
            Text = (ScreenName ?? "Stage Monitor").ToUpperInvariant(), FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = 22,
            LetterSpacing = 3, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right,
        };
        Grid.SetColumn(name, 2);
        top.Children.Add(name);
        grid.Children.Add(top);

        // A message from the media desk ("5 minutes", "Wrap up").
        if (layout.Booth && !string.IsNullOrWhiteSpace(frame?.Booth))
        {
            var booth = new Border
            {
                Background = OutputAccent, CornerRadius = new CornerRadius(14), Padding = new Thickness(36, 16), Margin = new Thickness(0, 24, 0, 0),
                Child = new TextBlock
                {
                    Text = frame!.Booth, FontFamily = Ui, FontWeight = FontWeight.ExtraBold, FontSize = 54 * k,
                    Foreground = OutputBlack, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center,
                },
            };
            Grid.SetRow(booth, 1);
            grid.Children.Add(booth);
        }

        var points = layout.SermonPoints ? items.LastOrDefault(i => i.Content.Points is not null)?.Content.Points : null;
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions(points is { Points.Count: > 0 } ? "*,40,0.55*" : "*"), Margin = new Thickness(0, 34, 0, 0) };
        Grid.SetRow(body, 2);
        grid.Children.Add(body);

        var main = new StackPanel { Spacing = 44, VerticalAlignment = VerticalAlignment.Center };
        body.Children.Add(main);

        if (frame?.Master == MasterMode.Logo) main.Children.Add(StageLine("ON SCREEN", "Logo", null, k));
        else
        {
            var words = items.Where(i => i.Layer is Layer.Scripture or Layer.Lyrics or Layer.Media || i.Content.Announcement is not null || i.Content.Presentation is not null || i.Content.LowerThird is not null)
                .Where(i => !i.Content.IsBlank).ToList();
            if (words.Count == 0)
                main.Children.Add(new TextBlock { Text = branding.ChurchName, FontFamily = Display, FontSize = 54, Foreground = Dim, HorizontalAlignment = HorizontalAlignment.Center });
            // A presentation: the slide on screen beside the next one, with the speaker notes underneath.
            if (words.Count > 0 && words[^1].Content.Presentation is { } deck)
            {
                main.Children.Add(StagePresentation(deck, k, layout.Next));
                words = [];
            }
            foreach (var i in words.TakeLast(2))
            {
                var label = i.Content.Lyrics is { } ly ? $"{ly.SongTitle} · {ly.PartLabel}".ToUpperInvariant()
                    : i.Content.Media is { } md ? md.Media.Kind switch { MediaKind.Video => "VIDEO PLAYING", MediaKind.Stream => "LIVE STREAM", MediaKind.Audio => "SOUND", _ => "PICTURE" }
                    : i.Content.Presentation is { } pv ? $"{pv.DeckTitle} · {pv.Position}".ToUpperInvariant()
                    : Sections.Get(i.Section).Title.ToUpperInvariant();
                var text = i.Content.Presentation is { } pt ? pt.Slide.Title : i.Content.Media is { } m ? m.Media.Title
                    : i.Content.Announcement?.Current(now).Slide?.Title ?? i.Content.LowerThird?.Name ?? i.Content.Text;
                if (i.Content.Logo) text = "Logo";
                main.Children.Add(StageLine(label, text, i.Content.Lyrics is null ? i.Content.Caption : null, k));
                if (layout.Next && !string.IsNullOrWhiteSpace(i.Content.Next))
                    main.Children.Add(StageNext(i.Content.Next!, k));
                if (i.Content.Media is { } mp && mp.Media.Kind == MediaKind.Video)
                {
                    var left = new TextBlock { Text = MediaTimeText(mp, now), FontFamily = Mono, FontSize = 64 * k, Foreground = OutputAccent };
                    _mediaLeft.Add((left, mp));
                    main.Children.Add(left);
                }
            }
        }

        if (points is { Points.Count: > 0 })
        {
            var list = new StackPanel { Spacing = 16, VerticalAlignment = VerticalAlignment.Center };
            list.Children.Add(new TextBlock { Text = "SERMON POINTS", FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = 22 * k, LetterSpacing = 3, Foreground = Dim });
            for (var n = 0; n < points.Points.Count; n++)
            {
                var current = n == points.Current;
                list.Children.Add(new Border
                {
                    Background = current ? Panel2 : Brushes.Transparent,
                    BorderBrush = current ? OutputAccent : Brushes.Transparent,
                    BorderThickness = new Thickness(6, 0, 0, 0),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(20, 10),
                    Child = new TextBlock
                    {
                        Text = $"{n + 1}. {points.Points[n]}", FontFamily = Ui, FontWeight = current ? FontWeight.Bold : FontWeight.Medium,
                        FontSize = (current ? 40 : 32) * k, Foreground = current ? Brushes.White : n < points.Current ? Dim : new SolidColorBrush(Color.Parse("#C8CAD0")),
                        TextWrapping = TextWrapping.Wrap,
                    },
                });
            }
            Grid.SetColumn(list, 2);
            body.Children.Add(new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = new Border { Width = 640, Child = list } }.Also(v => Grid.SetColumn(v, 2)));
        }
    }

    /// <summary>The words on screen now, for the stage (the newest two items, or what is covering the screen).</summary>
    private static List<LayerItem> StageWords(ScreenFrame? frame) =>
        (frame?.Items ?? []).Where(i => i.Layer is Layer.Scripture or Layer.Lyrics or Layer.Media || i.Content.Announcement is not null || i.Content.Presentation is not null || i.Content.LowerThird is not null)
            .Where(i => !i.Content.IsBlank).ToList();

    /// <summary>A hand-made stage layout: each box in its own place, its contents shrinking to fit.</summary>
    private void BuildStageBoxes(Panel root, ScreenFrame? frame, StageLayout layout, Branding branding, double k, DateTime now)
    {
        var items = frame?.Items ?? [];
        foreach (var raw in layout.Boxes!)
        {
            var box = raw.Clamped();
            var s = k * box.Scale;
            Control? content = box.Kind switch
            {
                StageBoxKind.Current => StageCurrent(frame, branding, s, now),
                StageBoxKind.Next => StageWords(frame).LastOrDefault()?.Content.Next is { Length: > 0 } next ? StageNext(next, s) : null,
                StageBoxKind.Clock => _clock = new TextBlock
                {
                    Text = ClockText(DateTime.Now), FontFamily = Mono, FontWeight = FontWeight.Medium, FontSize = 96 * s, Foreground = Brushes.White,
                },
                StageBoxKind.Countdown => StageCountdown(items.LastOrDefault(i => i.Content.Countdown is not null)?.Content.Countdown, s, now),
                StageBoxKind.SermonPoints => items.LastOrDefault(i => i.Content.Points is not null)?.Content.Points is { Points.Count: > 0 } pts ? StagePoints(pts, s) : null,
                StageBoxKind.Booth => string.IsNullOrWhiteSpace(frame?.Booth) ? null : new Border
                {
                    Background = OutputAccent, CornerRadius = new CornerRadius(14), Padding = new Thickness(36, 16),
                    Child = new TextBlock { Text = frame!.Booth, FontFamily = Ui, FontWeight = FontWeight.ExtraBold, FontSize = 60 * s, Foreground = OutputBlack, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
                },
                StageBoxKind.Message => frame?.Message is { } msg ? new Border
                {
                    BorderBrush = OutputAccent, BorderThickness = new Thickness(0, 0, 0, 4), Padding = new Thickness(10, 8),
                    Child = new TextBlock { Text = msg.TextAt(now), FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = 54 * s, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap },
                }.Also(b => { if (msg.Ticks) _messages.Add(((TextBlock)b.Child!, msg)); }) : null,
                StageBoxKind.ScreenName => new TextBlock
                {
                    Text = (ScreenName ?? "Stage Monitor").ToUpperInvariant(), FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = 28 * s, LetterSpacing = 3, Foreground = Dim,
                },
                _ => string.IsNullOrWhiteSpace(box.Text) ? null : new TextBlock
                {
                    Text = box.Text, FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = 60 * s, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap,
                },
            };
            if (content is null) continue;
            // Lay the box out at its real width so words wrap, then shrink the whole box if it is too tall.
            var inner = new Border { Width = Math.Max(40, box.W * W), Child = content };
            var fit = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = inner, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            var cell = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions($"{box.X:0.####}*,{box.W:0.####}*,{Math.Max(0.0001, 1 - box.X - box.W):0.####}*"),
                RowDefinitions = new RowDefinitions($"{box.Y:0.####}*,{box.H:0.####}*,{Math.Max(0.0001, 1 - box.Y - box.H):0.####}*"),
            };
            Grid.SetColumn(fit, 1);
            Grid.SetRow(fit, 1);
            cell.Children.Add(fit);
            root.Children.Add(cell);
        }
    }

    /// <summary>The Stage Monitor during a presentation: the slide on screen, the next slide, and the notes in big type.</summary>
    private static Control StagePresentation(PresentationShow p, double k, bool showNext)
    {
        static Control Framed(Control slide, IBrush ring, string label, double k) => new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = label, FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = 22 * k, LetterSpacing = 3, Foreground = ring },
                new Border { BorderBrush = ring, BorderThickness = new Thickness(4), CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = slide },
            },
        };
        const double slideW = 760;
        var slideH = slideW * p.Height / p.Width;
        Control Small(DeckSlide s, int step) => new Viewbox { Width = slideW, Height = slideH, Stretch = Stretch.Uniform, Child = DeckRenderer.AtStep(s, p.Look, p.Width, p.Height, step) };

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,40,*") };
        row.Children.Add(Framed(Small(p.Slide, p.Step), new SolidColorBrush(Color.Parse("#FF5A5F")), $"ON SCREEN · {p.Position}", k));
        if (showNext)
        {
            // The next click: more of this slide while it still has animations, otherwise the next slide.
            Control next = p.Step < p.Steps ? Small(p.Slide, p.Step + 1) : p.Next is { } n ? Small(n, 0) : new Border
            {
                Width = slideW, Height = slideH, Background = Panel2,
                Child = new TextBlock { Text = "End of the presentation", FontFamily = Ui, FontSize = 36, Foreground = Dim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            row.Children.Add(Framed(next, new SolidColorBrush(Color.Parse("#3DD68C")), p.Step < p.Steps ? $"NEXT · ANIMATION {p.Step + 1} OF {p.Steps}" : "NEXT", k).Also(c => Grid.SetColumn(c, 2)));
        }
        var stack = new StackPanel { Spacing = 30 };
        stack.Children.Add(new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = new Border { Width = slideW * 2 + 40, Child = row } });
        if (p.Notes.Trim().Length > 0)
            stack.Children.Add(new TextBlock
            {
                Text = p.Notes.Trim(), FontFamily = Ui, FontWeight = FontWeight.SemiBold, FontSize = 46 * k, LineHeight = 46 * k * 1.3,
                Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, MaxLines = 6, TextTrimming = TextTrimming.WordEllipsis,
            });
        return stack;
    }

    private static Control StageCurrent(ScreenFrame? frame, Branding branding, double s, DateTime now)
    {
        if (frame?.Master == MasterMode.Logo) return StageLine("ON SCREEN", "Logo", null, s);
        var words = StageWords(frame);
        if (words.Count == 0)
            return new TextBlock { Text = branding.ChurchName, FontFamily = Display, FontSize = 54 * s, Foreground = Dim };
        var i = words[^1];
        var label = i.Content.Lyrics is { } ly ? $"{ly.SongTitle} · {ly.PartLabel}".ToUpperInvariant()
            : i.Content.Media is { } md ? md.Media.Kind switch { MediaKind.Video => "VIDEO PLAYING", MediaKind.Stream => "LIVE STREAM", MediaKind.Audio => "SOUND", _ => "PICTURE" }
            : i.Content.Presentation is { } pv ? $"{pv.DeckTitle} · {pv.Position}".ToUpperInvariant()
            : Sections.Get(i.Section).Title.ToUpperInvariant();
        var text = i.Content.Presentation is { } pt ? pt.Slide.Title : i.Content.Media is { } m ? m.Media.Title : i.Content.Announcement?.Current(now).Slide?.Title ?? i.Content.LowerThird?.Name ?? i.Content.Text;
        if (i.Content.Logo) text = "Logo";
        return StageLine(label, text, i.Content.Lyrics is null ? i.Content.Caption : null, s);
    }

    private Control? StageCountdown(CountdownShow? countdown, double s, DateTime now)
    {
        if (countdown is null) return null;
        var time = new TextBlock { Text = countdown.Text(now), FontFamily = Mono, FontWeight = FontWeight.Bold, FontSize = 110 * s, Foreground = OutputAccent };
        _countdowns.Add(new OverlayRenderer.CountdownParts(time, time, countdown, OutputAccent));
        OverlayRenderer.Update(_countdowns[^1], now);
        return new StackPanel
        {
            Children =
            {
                new TextBlock { Text = countdown.Label.ToUpperInvariant(), FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = 26 * s, LetterSpacing = 3, Foreground = Dim },
                time,
            },
        };
    }

    private static Control StagePoints(SermonPoints points, double k)
    {
        var list = new StackPanel { Spacing = 16 };
        list.Children.Add(new TextBlock { Text = "SERMON POINTS", FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = 22 * k, LetterSpacing = 3, Foreground = Dim });
        for (var n = 0; n < points.Points.Count; n++)
        {
            var current = n == points.Current;
            list.Children.Add(new Border
            {
                Background = current ? Panel2 : Brushes.Transparent,
                BorderBrush = current ? OutputAccent : Brushes.Transparent,
                BorderThickness = new Thickness(6, 0, 0, 0),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(20, 10),
                Child = new TextBlock
                {
                    Text = $"{n + 1}. {points.Points[n]}", FontFamily = Ui, FontWeight = current ? FontWeight.Bold : FontWeight.Medium,
                    FontSize = (current ? 40 : 32) * k, Foreground = current ? Brushes.White : n < points.Current ? Dim : new SolidColorBrush(Color.Parse("#C8CAD0")),
                    TextWrapping = TextWrapping.Wrap,
                },
            });
        }
        return list;
    }

    private static Control StageLine(string label, string text, string? caption, double k)
    {
        var sp = new StackPanel { Spacing = 12 };
        sp.Children.Add(new TextBlock { Text = label, FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = 24 * k, LetterSpacing = 3, Foreground = OutputAccent });
        sp.Children.Add(new TextBlock
        {
            Text = text, FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = 80 * k, LineHeight = 100 * k,
            Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, MaxLines = 6, TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (!string.IsNullOrWhiteSpace(caption))
            sp.Children.Add(new TextBlock { Text = caption, FontFamily = Ui, FontWeight = FontWeight.SemiBold, FontSize = 36 * k, Foreground = Dim });
        return sp;
    }

    private static Control StageNext(string text, double k) => new StackPanel
    {
        Spacing = 8,
        Children =
        {
            new TextBlock { Text = "NEXT", FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = 22 * k, LetterSpacing = 3, Foreground = Dim },
            new TextBlock
            {
                Text = text, FontFamily = Ui, FontWeight = FontWeight.SemiBold, FontSize = 46 * k, LineHeight = 58 * k,
                Foreground = new SolidColorBrush(Color.Parse("#A9ACB3")), TextWrapping = TextWrapping.Wrap, MaxLines = 4,
                TextTrimming = TextTrimming.CharacterEllipsis,
            },
        },
    };
}

/// <summary>Small pictures from the media list (thumbnails and stills), loaded once.</summary>
public static class Thumbs
{
    private static readonly Dictionary<string, Bitmap?> Cache = new();

    public static Bitmap? Get(string path)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(path, out var b)) return b;
            try
            {
                using var fs = File.OpenRead(path);
                b = Bitmap.DecodeToWidth(fs, 1920, BitmapInterpolationMode.HighQuality);
            }
            catch (Exception) { b = null; }
            Cache[path] = b;
            return b;
        }
    }

    public static void Forget(string path)
    {
        lock (Cache) Cache.Remove(path);
    }
}

internal static class ControlExtensions
{
    public static T Also<T>(this T c, Action<T> a)
    {
        a(c);
        return c;
    }
}
