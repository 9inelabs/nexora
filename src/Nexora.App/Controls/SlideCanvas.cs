using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Nexora.App.ViewModels;
using Nexora.Core.Model;

namespace Nexora.App.Controls;

/// <summary>
/// The Presentations editing surface: the slide drawn exactly as the screens draw it, with selection handles over it.
/// Click to select (Shift adds), drag to move with smart guides, drag a handle to size (Shift keeps the shape), the round
/// handle turns, double-click words to type, drag on empty space to select several.
/// </summary>
public sealed class SlideCanvas : Panel
{
    private static readonly IBrush Gold = new SolidColorBrush(Color.Parse("#E2BE76"));
    private static readonly IBrush GuideBrush = new SolidColorBrush(Color.Parse("#FF5FA2"));
    private static readonly IBrush HoverBrush = new SolidColorBrush(Color.Parse("#805AA9F0"));
    private static readonly IBrush MarqueeFill = new SolidColorBrush(Color.Parse("#225AA9F0"));
    private static readonly IBrush MarqueeLine = new SolidColorBrush(Color.Parse("#5AA9F0"));

    private readonly PresentationsSectionViewModel _vm;
    private readonly Viewbox _view;
    private readonly Panel _stage;
    private readonly Panel _slideHost = new();
    private readonly Canvas _overlay = new() { Background = Brushes.Transparent };
    private readonly TextBox _typer;
    private string? _typing;

    private enum Drag { None, Move, Resize, Rotate, Marquee }
    private Drag _drag;
    private Point _start;
    private List<SlideObject> _from = [];
    private int _handle;
    private int _dragCount;
    private IReadOnlyList<SlideSnap.Guide> _guides = [];
    private Rect? _marquee;

    public SlideCanvas(PresentationsSectionViewModel vm)
    {
        _vm = vm;
        ClipToBounds = true;
        _typer = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Background = new SolidColorBrush(Color.Parse("#22000000")),
            BorderThickness = new Thickness(2), BorderBrush = Gold, Padding = new Thickness(0), IsVisible = false, MinHeight = 0,
        };
        _typer.TextChanged += (_, _) =>
        {
            if (_typing is { } id && _typer.IsVisible)
                _vm.Replace(_vm.Slide?.Objects.Where(o => o.Id == id).Select(o => o with { Text = _typer.Text ?? "" }).ToList() ?? [], "type:" + id);
        };
        _typer.LostFocus += (_, _) => StopTyping();
        _typer.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { StopTyping(); Focus(); e.Handled = true; }
        };
        _typer.GotFocus += (_, _) => _vm.TextFocused = true;

        _stage = new Panel { Children = { _slideHost, _overlay, new Canvas { Children = { _typer } } } };
        _view = new Viewbox { Stretch = Stretch.Uniform, Child = _stage, Margin = new Thickness(24) };
        Children.Add(_view);
        Background = new SolidColorBrush(Color.Parse("#0E0F11"));
        Focusable = true;

        _overlay.PointerPressed += OnPressed;
        _overlay.PointerMoved += OnMoved;
        _overlay.PointerReleased += OnReleased;
        _overlay.DoubleTapped += (_, e) =>
        {
            var p = e.GetPosition(_stage);
            if (HitObject(p) is { HasWords: true } o) StartTyping(o.Id);
        };
        vm.EditTextRequested += id => Avalonia.Threading.Dispatcher.UIThread.Post(() => StartTyping(id), Avalonia.Threading.DispatcherPriority.Background);
    }

    private double SW => _vm.SlideW;
    private double SH => _vm.SlideH;

    /// <summary>Draws the slide and the handles again.</summary>
    public void Refresh()
    {
        _stage.Width = SW;
        _stage.Height = SH;
        _slideHost.Children.Clear();
        if (_vm.Slide is { } slide)
        {
            // While typing, the words show in the text box only.
            var shown = _typing is { } t ? slide with { Objects = slide.Objects.Select(o => o.Id == t ? o with { Hidden = true } : o).ToList() } : slide;
            _slideHost.Children.Add(DeckRenderer.Build(shown, _vm.Theme, SW, SH, live: false));
        }
        else
            _slideHost.Children.Add(new TextBlock
            {
                Text = _vm.Deck is null ? "Press New to make a presentation." : "Add a slide to start.",
                FontSize = 44, Foreground = new SolidColorBrush(Color.Parse("#8A8D94")),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            });
        DrawOverlay();
    }

    // ---------- Handles ----------

    /// <summary>One screen pixel in slide units (handles stay the same size at any zoom).</summary>
    private double Px
    {
        get
        {
            var b = _view.Bounds;
            var scale = Math.Min((b.Width - 48) / SW, (b.Height - 48) / SH);
            return scale > 0.01 ? 1 / scale : 2;
        }
    }

    private void DrawOverlay()
    {
        _overlay.Children.Clear();
        _overlay.Width = SW;
        _overlay.Height = SH;
        var px = Px;
        var sel = _vm.SelectedObjects;
        foreach (var o in sel)
        {
            var (x, y, w, h) = DeckRenderer.Box(o, SW, SH);
            var box = new Rectangle
            {
                Width = Math.Max(w, 1), Height = Math.Max(h, 1), Stroke = o.Locked ? HoverBrush : Gold, StrokeThickness = 2 * px,
                RenderTransformOrigin = RelativePoint.Center, RenderTransform = new RotateTransform(o.Rotation), IsHitTestVisible = false,
            };
            Canvas.SetLeft(box, x);
            Canvas.SetTop(box, y);
            _overlay.Children.Add(box);
            if (sel.Count == 1)
            {
                var tag = new Border
                {
                    Background = Gold, CornerRadius = new CornerRadius(4 * px), Padding = new Thickness(6 * px, 2 * px), IsHitTestVisible = false,
                    Child = new TextBlock { Text = o.Locked ? o.Name + " · locked" : o.Name, FontSize = 12 * px, FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(Color.Parse("#17140C")) },
                };
                Canvas.SetLeft(tag, x);
                Canvas.SetTop(tag, y - 24 * px);
                _overlay.Children.Add(tag);
            }
        }
        if (sel is [var only] && !only.Locked && _typing is null)
        {
            foreach (var (hx, hy, i) in Handles(only))
            {
                var size = 12 * px;
                var dot = new Rectangle { Width = size, Height = size, Fill = Brushes.White, Stroke = Gold, StrokeThickness = 2 * px, IsHitTestVisible = false };
                if (i == 8) dot = new Rectangle { Width = size, Height = size, RadiusX = size / 2, RadiusY = size / 2, Fill = Gold, IsHitTestVisible = false };
                Canvas.SetLeft(dot, hx - size / 2);
                Canvas.SetTop(dot, hy - size / 2);
                _overlay.Children.Add(dot);
            }
        }
        foreach (var g in _guides)
        {
            var line = g.Vertical
                ? new Line { StartPoint = new Point(g.At * SW, 0), EndPoint = new Point(g.At * SW, SH) }
                : new Line { StartPoint = new Point(0, g.At * SH), EndPoint = new Point(SW, g.At * SH) };
            line.Stroke = GuideBrush;
            line.StrokeThickness = 1.5 * px;
            line.IsHitTestVisible = false;
            _overlay.Children.Add(line);
        }
        if (_marquee is { } m)
        {
            var r = new Rectangle { Width = m.Width, Height = m.Height, Fill = MarqueeFill, Stroke = MarqueeLine, StrokeThickness = px, IsHitTestVisible = false };
            Canvas.SetLeft(r, m.X);
            Canvas.SetTop(r, m.Y);
            _overlay.Children.Add(r);
        }
    }

    /// <summary>The 8 sizing handles (0 top-left, clockwise) and the turning handle (8), unturned.</summary>
    private IEnumerable<(double X, double Y, int I)> Handles(SlideObject o)
    {
        var (x, y, w, h) = DeckRenderer.Box(o, SW, SH);
        if (o.Kind == SlideObjectKind.Line)
        {
            yield return (x, y, 0);
            yield return (x + w, y + h, 4);
            yield break;
        }
        var c = new Point(x + w / 2, y + h / 2);
        (double, double) R(double px, double py)
        {
            if (Math.Abs(o.Rotation) < 0.01) return (px, py);
            var a = o.Rotation * Math.PI / 180;
            var dx = px - c.X;
            var dy = py - c.Y;
            return (c.X + dx * Math.Cos(a) - dy * Math.Sin(a), c.Y + dx * Math.Sin(a) + dy * Math.Cos(a));
        }
        double[][] pts = [[x, y], [x + w / 2, y], [x + w, y], [x + w, y + h / 2], [x + w, y + h], [x + w / 2, y + h], [x, y + h], [x, y + h / 2]];
        for (var i = 0; i < 8; i++)
        {
            var (a, b) = R(pts[i][0], pts[i][1]);
            yield return (a, b, i);
        }
        var (rx, ry) = R(x + w / 2, y - 36 * Px);
        yield return (rx, ry, 8);
    }

    // ---------- Pointer ----------

    private SlideObject? HitObject(Point p) =>
        _vm.Slide?.Objects.LastOrDefault(o => !o.Hidden && Contains(o, p));

    private bool Contains(SlideObject o, Point p)
    {
        var (x, y, w, h) = DeckRenderer.Box(o, SW, SH);
        var slack = o.Kind == SlideObjectKind.Line ? 14 * Px : 0;
        // Undo the turn so the test is against the box as drawn.
        if (Math.Abs(o.Rotation) > 0.01)
        {
            var c = new Point(x + w / 2, y + h / 2);
            var a = -o.Rotation * Math.PI / 180;
            var dx = p.X - c.X;
            var dy = p.Y - c.Y;
            p = new Point(c.X + dx * Math.Cos(a) - dy * Math.Sin(a), c.Y + dx * Math.Sin(a) + dy * Math.Cos(a));
        }
        return p.X >= x - slack && p.X <= x + w + slack && p.Y >= y - slack && p.Y <= y + h + slack;
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_typing is not null) StopTyping();
        Focus();
        var p = e.GetPosition(_stage);
        _start = p;
        _guides = [];
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (!_vm.MayEdit) return;

        if (_vm.One is { Locked: false } one)
        {
            foreach (var (hx, hy, i) in Handles(one))
            {
                if (Math.Abs(p.X - hx) > 10 * Px || Math.Abs(p.Y - hy) > 10 * Px) continue;
                _drag = i == 8 ? Drag.Rotate : Drag.Resize;
                _handle = i;
                _from = [one];
                _dragCount++;
                e.Pointer.Capture(_overlay);
                return;
            }
        }
        if (HitObject(p) is { } hit)
        {
            if (shift || !_vm.Selected.Contains(hit.Id)) _vm.Select(hit.Id, shift);
            _from = _vm.SelectedObjects.Where(o => !o.Locked).ToList();
            _drag = _from.Count > 0 ? Drag.Move : Drag.None;
            _dragCount++;
            e.Pointer.Capture(_overlay);
            return;
        }
        if (!shift) _vm.Select(null);
        _drag = Drag.Marquee;
        _marquee = new Rect(p, p);
        e.Pointer.Capture(_overlay);
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_drag == Drag.None) return;
        var p = e.GetPosition(_stage);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var dx = (p.X - _start.X) / SW;
        var dy = (p.Y - _start.Y) / SH;
        var others = _vm.Slide?.Objects.Where(o => !o.Hidden && _from.All(f => f.Id != o.Id)).ToList() ?? [];
        switch (_drag)
        {
            case Drag.Move:
            {
                if (Math.Abs(p.X - _start.X) < 2 * Px && Math.Abs(p.Y - _start.Y) < 2 * Px) return;
                // Snap the whole selection as one box.
                var l = _from.Min(o => o.X) + dx;
                var t = _from.Min(o => o.Y) + dy;
                var r = _from.Max(o => o.X + o.W) + dx;
                var b = _from.Max(o => o.Y + o.H) + dy;
                var probe = new SlideObject("probe", SlideObjectKind.Shape, "", l, t, r - l, b - t);
                var (snapped, guides) = e.KeyModifiers.HasFlag(KeyModifiers.Alt) ? (probe, []) : SlideSnap.Snap(probe, others, false);
                _guides = guides;
                var ax = snapped.X - l;
                var ay = snapped.Y - t;
                _vm.Replace(_from.Select(o => o with { X = o.X + dx + ax, Y = o.Y + dy + ay }).ToList(), "drag" + _dragCount);
                break;
            }
            case Drag.Resize:
            {
                var o = _from[0];
                var next = Resized(o, _handle, dx, dy, shift);
                if (_handle is 3 or 4 or 5 && Math.Abs(o.Rotation) < 0.01 && o.Kind != SlideObjectKind.Line && !shift)
                {
                    var (s, guides) = SlideSnap.Snap(next, others, true);
                    next = s;
                    _guides = guides;
                }
                _vm.Replace([next], "drag" + _dragCount);
                break;
            }
            case Drag.Rotate:
            {
                var o = _from[0];
                var (x, y, w, h) = DeckRenderer.Box(o, SW, SH);
                var angle = Math.Atan2(p.Y - (y + h / 2), p.X - (x + w / 2)) * 180 / Math.PI + 90;
                angle = shift ? Math.Round(angle / 15) * 15 : Math.Abs(angle % 90) < 3 || Math.Abs(angle % 90) > 87 ? Math.Round(angle / 90) * 90 : Math.Round(angle);
                if (angle > 180) angle -= 360;
                _vm.Replace([o with { Rotation = angle }], "drag" + _dragCount);
                break;
            }
            case Drag.Marquee:
                _marquee = new Rect(Math.Min(_start.X, p.X), Math.Min(_start.Y, p.Y), Math.Abs(p.X - _start.X), Math.Abs(p.Y - _start.Y));
                DrawOverlay();
                break;
        }
    }

    private SlideObject Resized(SlideObject o, int handle, double dx, double dy, bool keepShape)
    {
        if (o.Kind == SlideObjectKind.Line)
            return handle == 0 ? o with { X = o.X + dx, Y = o.Y + dy, W = o.W - dx, H = o.H - dy } : o with { W = o.W + dx, H = o.H + dy };
        // Turned objects size along their own sides.
        if (Math.Abs(o.Rotation) > 0.01)
        {
            var a = -o.Rotation * Math.PI / 180;
            var px = dx * SW;
            var py = dy * SH;
            (dx, dy) = ((px * Math.Cos(a) - py * Math.Sin(a)) / SW, (px * Math.Sin(a) + py * Math.Cos(a)) / SH);
        }
        double l = o.X, t = o.Y, r = o.X + o.W, b = o.Y + o.H;
        if (handle is 0 or 6 or 7) l += dx;
        if (handle is 2 or 3 or 4) r += dx;
        if (handle is 0 or 1 or 2) t += dy;
        if (handle is 4 or 5 or 6) b += dy;
        var min = SlideObject.MinSize;
        if (r - l < min) { if (handle is 0 or 6 or 7) l = r - min; else r = l + min; }
        if (b - t < min) { if (handle is 0 or 1 or 2) t = b - min; else b = t + min; }
        var next = o with { X = l, Y = t, W = r - l, H = b - t };
        var keep = keepShape || o.Kind is SlideObjectKind.Picture or SlideObjectKind.QrCode && handle is 0 or 2 or 4 or 6;
        if (keep && handle is 0 or 2 or 4 or 6 && o.W > 0 && o.H > 0)
        {
            var ratio = o.H / o.W;
            var h = next.W * ratio;
            next = handle is 0 or 2 ? next with { Y = b - h, H = h } : next with { H = h };
        }
        return next;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        e.Pointer.Capture(null);
        if (_drag == Drag.Marquee && _marquee is { } m && _vm.Slide is { } slide)
        {
            var ids = slide.Objects.Where(o => !o.Hidden && !o.Locked)
                .Where(o => m.Intersects(new Rect(o.X * SW, o.Y * SH, Math.Max(1, o.W * SW), Math.Max(1, o.H * SH))))
                .Select(o => o.Id);
            if (m.Width > 3 * Px || m.Height > 3 * Px)
                _vm.SelectIds(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? _vm.Selected.Union(ids).ToList() : ids.ToList());
        }
        _drag = Drag.None;
        _marquee = null;
        _guides = [];
        DrawOverlay();
    }

    // ---------- Typing on the slide ----------

    public void StartTyping(string id)
    {
        if (!_vm.MayEdit || _vm.Slide?.Objects.FirstOrDefault(o => o.Id == id) is not { HasWords: true } o) return;
        if (o.Kind == SlideObjectKind.Verse) return; // a verse takes its words from the reference
        _typing = id;
        if (!_vm.Selected.Contains(id)) _vm.SelectIds([id]);
        var (x, y, w, h) = DeckRenderer.Box(o, SW, SH);
        _typer.Text = o.Text;
        _typer.FontFamily = ScriptureRenderer.Font(o.Font);
        _typer.FontSize = o.FontSize;
        _typer.FontWeight = o.Bold ? FontWeight.Bold : FontWeight.Normal;
        _typer.FontStyle = o.Italic ? FontStyle.Italic : FontStyle.Normal;
        _typer.Foreground = DeckRenderer.Brush(o.Colour);
        _typer.TextAlignment = o.Align switch { "center" => TextAlignment.Center, "right" => TextAlignment.Right, _ => TextAlignment.Left };
        _typer.VerticalContentAlignment = o.VAlign switch { "middle" => VerticalAlignment.Center, "bottom" => VerticalAlignment.Bottom, _ => VerticalAlignment.Top };
        _typer.CaretBrush = DeckRenderer.Brush(o.Colour);
        _typer.Width = w;
        _typer.Height = Math.Max(h, o.FontSize * 1.4);
        _typer.RenderTransformOrigin = RelativePoint.Center;
        _typer.RenderTransform = new RotateTransform(o.Rotation);
        Canvas.SetLeft(_typer, x);
        Canvas.SetTop(_typer, y);
        _typer.IsVisible = true;
        Refresh();
        _typer.Focus();
        _typer.SelectAll();
    }

    public void StopTyping()
    {
        if (_typing is null) return;
        _typing = null;
        _typer.IsVisible = false;
        _vm.TextFocused = false;
        Refresh();
    }

    public bool IsTyping => _typing is not null;

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        DrawOverlay();
    }
}
