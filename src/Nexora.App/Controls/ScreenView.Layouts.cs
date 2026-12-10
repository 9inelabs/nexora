using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Nexora.App.Services;
using Nexora.Core.Model;

namespace Nexora.App.Controls;

/// <summary>
/// Multi-view layouts: two or more terminals on one screen, each in its own box. Boxes are kept from one frame to
/// the next (by the terminal in them), so when the layout changes they glide to their new place and size; the words
/// in a box are laid out again for its new size, and a terminal joining the layout animates in.
/// </summary>
public sealed partial class ScreenView
{
    /// <summary>Under everything else the screen shows: lower thirds, props, messages and breakers stay on top.</summary>
    private readonly Canvas _layoutLayer = new() { IsHitTestVisible = false, ClipToBounds = true };
    private readonly Dictionary<string, BoxView> _boxes = new();
    private ScreenLayout? _layoutShown;
    private bool _layoutHolding;

    private sealed class BoxView
    {
        public required Border Frame { get; init; }
        public required Panel Inner { get; init; }
        public string Sig = "";
        public LayerItem? Item;
        public (double X, double Y, double W, double H) Rect;
        public readonly List<Action> Releases = [];
        public readonly List<Action> Ticks = [];
        public int AnnouncementIndex = -1;
        public BoxFit Fit;
    }

    private static readonly Easing Glide = new CubicEaseInOut();

    /// <summary>Words in a box are laid out on at least this much height (canvas units), then scaled to the box.</summary>
    private const double MinBoxSide = 760;

    /// <summary>The layout this view shows (none on the Stage Monitor or a test pattern).</summary>
    private ScreenLayout? WantedLayout()
    {
        var f = Frame;
        if (f?.Layout is not { } layout || Kind == ScreenKind.Stage || TestPattern) return null;
        return layout;
    }

    /// <summary>True when the boxes are what the audience sees (the logo, black or the rehearsal logo cover them).</summary>
    private bool LayoutVisible(ScreenFrame? f) =>
        f?.Master == MasterMode.None && !(IsOutput && f.Rehearsal && Kind == ScreenKind.Audience);

    /// <summary>
    /// What the screen draws underneath, outside the boxes, while a layout is up: the pictures and words move into the
    /// boxes, the sound, lower thirds, countdowns, announcements, props and messages stay.
    /// </summary>
    private ScreenFrame? BaseFrame(ScreenFrame? f)
    {
        if (f is null || WantedLayout() is not { } layout) return f;
        return f with
        {
            Items = f.Items.Where(i => !layout.Has(i.SourceKey) && i.Layer switch
            {
                Layer.Camera or Layer.Scripture or Layer.Lyrics => false,
                Layer.Media => i.Content.Media is { Media.Kind: MediaKind.Audio },
                _ => true,
            }).ToList(),
        };
    }

    /// <summary>The terminal the screen shows full when there is no layout: the box it is in grows to fill the screen.</summary>
    private static string? MainSource(ScreenFrame? f)
    {
        var items = f?.Items ?? [];
        return items.LastOrDefault(i => i.Content.Media is { Media.Kind: not MediaKind.Audio })?.SourceKey
            ?? items.LastOrDefault(i => i.Layer == Layer.Camera)?.SourceKey
            ?? items.LastOrDefault(i => i.Layer is Layer.Scripture or Layer.Lyrics)?.SourceKey;
    }

    private static string BoxKey(LayoutSlot s) => s.SourceKey ?? "empty:" + s.BoxId;

    /// <summary>
    /// The layout went away: the box with what will show full grows back to the whole screen and the others fade,
    /// then the screen draws as usual. Returns false when there was nothing to animate.
    /// </summary>
    private bool CollapseLayout()
    {
        if (_layoutShown is not { } shown || WantedLayout() is not null) return false;
        var instant = _instantBreaker || !Animate || !this.IsAttachedToVisualTree() || _boxes.Count == 0 || shown.TransitionMs < 20
            || !LayoutVisible(Frame);
        _layoutShown = null;
        if (instant)
        {
            DropLayout();
            return false;
        }
        var ms = shown.TransitionMs;
        var main = MainSource(Frame);
        foreach (var (key, box) in _boxes)
        {
            if (key == main)
            {
                box.Frame.ZIndex = 10;
                MoveBox(box, (0, 0, W, H), 0, ms);
            }
            else FadeOut(box.Frame, ms * 0.6);
        }
        _layoutHolding = true;
        DispatcherTimer.RunOnce(() =>
        {
            _layoutHolding = false;
            _cutNext = true;
            Rebuild();
            _cutNext = false;
            DropLayout();
        }, TimeSpan.FromMilliseconds(ms + 20));
        return true;
    }

    /// <summary>Puts the boxes where the layout wants them, with what their terminals show now.</summary>
    private void UpdateLayout(ScreenFrame? before)
    {
        var want = WantedLayout();
        if (want is null)
        {
            if (_boxes.Count > 0 && !_layoutHolding) DropLayout();
            _layoutShown = null;
            return;
        }
        var frame = Frame;
        var branding = Branding ?? Core.Model.Branding.Default;
        var instant = _instantBreaker || !Animate || !this.IsAttachedToVisualTree() || want.TransitionMs < 20;
        var ms = want.TransitionMs;
        var fresh = _layoutShown is null;
        _layoutShown = want;

        // What shows between the boxes; hidden under the logo and black.
        try { _layoutLayer.Background = new SolidColorBrush(Color.Parse(want.Layout.Background)); }
        catch (FormatException) { _layoutLayer.Background = OutputBlack; }
        var visible = LayoutVisible(frame);
        _layoutLayer.Transitions = instant ? null : [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(300), Easing = new CubicEaseOut() }];
        _layoutLayer.Opacity = visible ? 1 : 0;
        _layoutLayer.Width = W;
        _layoutLayer.Height = H;

        // A layout coming up over one picture: the terminal that was full screen starts full and moves to its box.
        var wasFull = fresh ? MainSource(before) : null;
        var boxes = want.Layout.BoxesFor(W / H);
        var keep = new HashSet<string>();
        var order = 0;
        foreach (var slot in want.Slots)
        {
            if (boxes.FirstOrDefault(b => b.Id == slot.BoxId) is not { } lb) continue;
            var key = BoxKey(slot);
            if (!keep.Add(key)) continue;
            var rect = LayoutInfo.Place(lb, want.Layout.Gap, W, H);
            var full = lb.X <= 0 && lb.Y <= 0 && lb.W >= 1 && lb.H >= 1;
            var corner = full ? 0 : want.Layout.Corner;
            if (!_boxes.TryGetValue(key, out var box))
            {
                box = NewBox();
                _boxes[key] = box;
                _layoutLayer.Children.Add(box.Frame);
                if (instant || (fresh && wasFull is null))
                {
                    SetRect(box, rect);
                    box.Frame.CornerRadius = new CornerRadius(corner);
                    if (!instant) FadeIn(box.Frame, ms * 0.7, 0);
                }
                else if (fresh && key == wasFull)
                {
                    // Starts as the whole screen, exactly as it was, then moves into its box.
                    SetRect(box, (0, 0, W, H));
                    box.Frame.CornerRadius = new CornerRadius(0);
                    MoveBox(box, rect, corner, ms);
                }
                else
                {
                    // Joins the layout once the others have made room: slides a little, grows or just fades in.
                    var (dx, dy) = want.Layout.Enter == LayoutEnter.Slide ? EnterFrom(lb) : (0, 0);
                    var start = want.Layout.Enter == LayoutEnter.Scale
                        ? (rect.X + rect.W * 0.08, rect.Y + rect.H * 0.08, rect.W * 0.84, rect.H * 0.84)
                        : (rect.X + dx * W * 0.06, rect.Y + dy * H * 0.06, rect.W, rect.H);
                    SetRect(box, start);
                    box.Frame.CornerRadius = new CornerRadius(corner);
                    box.Frame.Opacity = 0;
                    var delay = ms * 0.5;
                    var box1 = box;
                    DispatcherTimer.RunOnce(() =>
                    {
                        if (!_boxes.ContainsValue(box1)) return;
                        MoveBox(box1, rect, corner, ms * 0.7);
                        FadeIn(box1.Frame, ms * 0.6, 0);
                    }, TimeSpan.FromMilliseconds(Math.Max(1, delay)));
                }
            }
            else if (instant)
            {
                SetRect(box, rect);
                box.Frame.CornerRadius = new CornerRadius(corner);
                box.Frame.Opacity = 1;
            }
            else if (box.Rect != rect) MoveBox(box, rect, corner, ms);
            box.Frame.ZIndex = full ? 0 : ++order;
            box.Rect = rect;
            var border = full ? 0 : want.Layout.Border;
            box.Frame.BorderThickness = new Thickness(border);
            box.Frame.BorderBrush = border > 0 ? BrushOf(want.Layout.BorderColour, OutputAccent) : null;
            SetBoxContent(box, slot.Item, rect.W, rect.H, branding, instant ? 0 : ms, slot.Fit);
        }

        // Terminals that left the layout fade away.
        foreach (var (key, box) in _boxes.Where(kv => !keep.Contains(kv.Key)).ToList())
        {
            _boxes.Remove(key);
            if (instant) RemoveBox(box);
            else
            {
                FadeOut(box.Frame, ms * 0.45);
                DispatcherTimer.RunOnce(() => RemoveBox(box), TimeSpan.FromMilliseconds(ms * 0.45 + 60));
            }
        }
    }

    /// <summary>Which way a box joining the layout comes from: the nearest edge of the screen.</summary>
    private static (double Dx, double Dy) EnterFrom(LayoutBox b)
    {
        var cx = b.X + b.W / 2;
        var cy = b.Y + b.H / 2;
        if (Math.Abs(cx - 0.5) >= Math.Abs(cy - 0.5)) return (cx >= 0.5 ? 1 : -1, 0);
        return (0, cy >= 0.5 ? 1 : -1);
    }

    private static BoxView NewBox()
    {
        var inner = new Panel();
        var frame = new Border { ClipToBounds = true, Child = inner, IsHitTestVisible = false };
        return new BoxView { Frame = frame, Inner = inner };
    }

    private static void SetRect(BoxView box, (double X, double Y, double W, double H) r)
    {
        box.Frame.Transitions = null;
        Avalonia.Controls.Canvas.SetLeft(box.Frame, r.X);
        Avalonia.Controls.Canvas.SetTop(box.Frame, r.Y);
        box.Frame.Width = r.W;
        box.Frame.Height = r.H;
        box.Rect = r;
    }

    private static void MoveBox(BoxView box, (double X, double Y, double W, double H) r, double corner, double ms)
    {
        var d = TimeSpan.FromMilliseconds(Math.Max(1, ms));
        box.Frame.Transitions =
        [
            new DoubleTransition { Property = Avalonia.Controls.Canvas.LeftProperty, Duration = d, Easing = Glide },
            new DoubleTransition { Property = Avalonia.Controls.Canvas.TopProperty, Duration = d, Easing = Glide },
            new DoubleTransition { Property = WidthProperty, Duration = d, Easing = Glide },
            new DoubleTransition { Property = HeightProperty, Duration = d, Easing = Glide },
            new DoubleTransition { Property = OpacityProperty, Duration = d, Easing = Glide },
            new CornerRadiusTransition { Property = Border.CornerRadiusProperty, Duration = d, Easing = Glide },
        ];
        var frame = box.Frame;
        Dispatcher.UIThread.Post(() =>
        {
            Avalonia.Controls.Canvas.SetLeft(frame, r.X);
            Avalonia.Controls.Canvas.SetTop(frame, r.Y);
            frame.Width = r.W;
            frame.Height = r.H;
            frame.CornerRadius = new CornerRadius(corner);
        }, DispatcherPriority.Render);
        box.Rect = r;
    }

    private static void FadeIn(Control c, double ms, double from)
    {
        c.Opacity = from;
        var list = c.Transitions?.Where(t => t is not DoubleTransition { Property: var p } || p != OpacityProperty).ToList() ?? [];
        list.Add(new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(Math.Max(1, ms)), Easing = new CubicEaseOut() });
        var t = new Transitions();
        t.AddRange(list);
        c.Transitions = t;
        Dispatcher.UIThread.Post(() => c.Opacity = 1, DispatcherPriority.Render);
    }

    private static void FadeOut(Control c, double ms)
    {
        var list = c.Transitions?.Where(t => t is not DoubleTransition { Property: var p } || p != OpacityProperty).ToList() ?? [];
        list.Add(new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(Math.Max(1, ms)), Easing = new CubicEaseOut() });
        var t = new Transitions();
        t.AddRange(list);
        c.Transitions = t;
        Dispatcher.UIThread.Post(() => c.Opacity = 0, DispatcherPriority.Render);
    }

    private void RemoveBox(BoxView box)
    {
        _layoutLayer.Children.Remove(box.Frame);
        foreach (var r in box.Releases) r();
        box.Releases.Clear();
        box.Ticks.Clear();
    }

    private void DropLayout()
    {
        foreach (var box in _boxes.Values) RemoveBox(box);
        _boxes.Clear();
        _layoutLayer.Children.Clear();
        _layoutLayer.Background = null;
        _layoutShown = null;
    }

    /// <summary>
    /// Fills a box with its terminal's picture. Cameras and videos draw straight into the box at any size, so they
    /// move smoothly; words are laid out for the box's size (again when it changes) and cross-fade.
    /// </summary>
    private static IBrush BrushOf(string hex, IBrush fallback)
    {
        try { return new SolidColorBrush(Color.Parse(hex)); }
        catch (FormatException) { return fallback; }
    }

    private void SetBoxContent(BoxView box, LayerItem? item, double w, double h, Branding branding, double ms, BoxFit fit = BoxFit.Auto)
    {
        var liveVideo = LiveVideo && item?.Content is { Camera: not null } or { Media.Media.Kind: MediaKind.Video or MediaKind.Stream };
        var sig = item is null ? $"empty/{LiveVideo}/{IsOutput}"
            : liveVideo ? $"video/{item.SourceKey}/{Hash(item.Content)}/{fit}"
            : $"{(int)w}x{(int)h}/{item.SourceKey}/{Hash(item.Content)}/{Clean}/{Kind}/{branding.ChurchName}/{branding.LogoPngBase64?.Length}";
        if (sig == box.Sig) return;
        box.Sig = sig;
        box.Item = item;
        box.Fit = fit;

        var oldReleases = box.Releases.ToList();
        box.Releases.Clear();
        box.Ticks.Clear();
        box.AnnouncementIndex = -1;

        Control content;
        if (item is null) content = EmptyBox();
        else if (liveVideo && item.Content.Camera is { } cam)
        {
            var feed = CameraFeeds.Acquire(cam);
            box.Releases.Add(() => CameraFeeds.Release(cam));
            content = new VideoView { Feed = feed, Fill = fit != BoxFit.Whole };
        }
        else if (liveVideo && item.Content.Media is { } play)
        {
            var feed = MediaSync.Acquire(play);
            box.Releases.Add(() => MediaSync.Release(play));
            if (feed is VlcFeed vf) vf.SetAdjust(play.Media.Adjust);
            var panel = new Panel { Background = Brushes.Black };
            // A video shows whole unless the box asks to be filled; a camera fills unless it asks to show whole.
            panel.Children.Add(new VideoView { Feed = feed, Fill = fit == BoxFit.Fill, HoldOnLoss = TimeSpan.Zero });
            content = panel;
        }
        else content = new Viewbox { Stretch = Stretch.UniformToFill, Child = BoxPicture(box, item, w, h, branding) };

        var olds = box.Inner.Children.ToList();
        box.Inner.Children.Add(content);
        if (ms < 20 || olds.Count == 0)
        {
            foreach (var o in olds) box.Inner.Children.Remove(o);
            foreach (var r in oldReleases) r();
            return;
        }
        // The new picture fades in over the old one, then the old one goes (and its video is let go).
        var fade = Math.Clamp(ms * 0.5, 160, 400);
        FadeIn(content, fade, 0);
        DispatcherTimer.RunOnce(() =>
        {
            foreach (var o in olds) box.Inner.Children.Remove(o);
            foreach (var r in oldReleases) r();
        }, TimeSpan.FromMilliseconds(fade + 60));
    }

    /// <summary>A terminal's content drawn as if the box were the whole screen, in the box's own shape.</summary>
    private Control BoxPicture(BoxView box, LayerItem item, double w, double h, Branding branding)
    {
        // A small box is laid out as a bigger screen of the same shape and scaled down, so a whole verse still fits.
        var k = Math.Max(1, MinBoxSide / Math.Min(w, h));
        w *= k;
        h *= k;
        var panel = new Panel { Width = w, Height = h, Background = OutputBlack };
        using var scope = CanvasSize.Use(w, h);
        var releases = _releases.Count;
        var countdowns = _countdowns.Count;
        var ministers = _ministers.Count;
        var left = _mediaLeft.Count;
        var annBefore = _announcementIndex;
        _announcementIndex = -1;
        ScriptureRenderer.VideoLoop = LoopLayer;
        try
        {
            // The words fill their box (the box is already the "lower third" of a strip layout), on Broadcast too.
            var single = new ScreenFrame(Frame?.ScreenId ?? "", MasterMode.None, [item], Text: TextLook.Full);
            BuildAudience(panel, single, branding, Kind == ScreenKind.Broadcast, inBox: true);
        }
        finally { ScriptureRenderer.VideoLoop = null; }

        // What the box built belongs to the box: it is let go and updated with it, not with the rest of the screen.
        box.Releases.AddRange(_releases.Skip(releases));
        _releases.RemoveRange(releases, _releases.Count - releases);
        foreach (var c in _countdowns.Skip(countdowns).ToList()) box.Ticks.Add(() => OverlayRenderer.Update(c, DateTime.UtcNow));
        _countdowns.RemoveRange(countdowns, _countdowns.Count - countdowns);
        foreach (var m in _ministers.Skip(ministers).ToList()) box.Ticks.Add(() => m.Update(DateTime.UtcNow));
        _ministers.RemoveRange(ministers, _ministers.Count - ministers);
        foreach (var (text, play) in _mediaLeft.Skip(left).ToList()) box.Ticks.Add(() => text.Text = MediaTimeText(play, DateTime.UtcNow));
        _mediaLeft.RemoveRange(left, _mediaLeft.Count - left);
        box.AnnouncementIndex = _announcementIndex;
        _announcementIndex = annBefore;
        return panel;
    }

    /// <summary>A box with nothing in it: the gap colour on the screens, a dashed outline on the previews.</summary>
    private Control EmptyBox()
    {
        if (IsOutput || LiveVideo) return new Panel { Background = Brushes.Transparent };
        return new Border
        {
            Background = new SolidColorBrush(Color.Parse("#17181C")),
            Child = new TextBlock
            {
                Text = "EMPTY BOX", FontFamily = Ui, FontWeight = FontWeight.Bold, FontSize = 40, LetterSpacing = 6,
                Foreground = Dim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    /// <summary>Keeps the boxes' clocks and countdowns going, and moves an announcement loop on.</summary>
    private void TickLayout()
    {
        if (_boxes.Count == 0) return;
        foreach (var box in _boxes.Values)
            foreach (var t in box.Ticks) t();
        foreach (var box in _boxes.Values)
        {
            if (box.AnnouncementIndex < 0 || box.Item?.Content.Announcement is not { } a) continue;
            if (a.Current(DateTime.UtcNow).Index == box.AnnouncementIndex) continue;
            box.Sig = "";
            var (cw, ch) = CanvasFor();
            using var scope = CanvasSize.Use(cw, ch);
            SetBoxContent(box, box.Item, box.Rect.W, box.Rect.H, Branding ?? Core.Model.Branding.Default, 400, box.Fit);
        }
    }
}
