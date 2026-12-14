using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Nexora.App.Controls;

/// <summary>Turns colours into "#RRGGBB" and back, and between RGB and hue/saturation/brightness.</summary>
public static class ColourMath
{
    public static bool TryParse(string? text, out Color colour)
    {
        colour = Colors.White;
        var t = (text ?? "").Trim();
        if (t.Length == 0) return false;
        if (!t.StartsWith('#') && t.Length is 3 or 6 or 8 && t.All(Uri.IsHexDigit)) t = "#" + t;
        return Color.TryParse(t, out colour);
    }

    public static string Hex(Color c) => c.A == 255 ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>Hue 0-360, saturation and value 0-1.</summary>
    public static (double H, double S, double V) ToHsv(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = 0;
        if (d > 0)
        {
            if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * (((b - r) / d) + 2);
            else h = 60 * (((r - g) / d) + 4);
        }
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max, max);
    }

    public static Color FromHsv(double h, double s, double v, byte a = 255)
    {
        h = ((h % 360) + 360) % 360;
        s = Math.Clamp(s, 0, 1);
        v = Math.Clamp(v, 0, 1);
        double c = v * s, x = c * (1 - Math.Abs((h / 60) % 2 - 1)), m = v - c;
        (double r, double g, double b) = (int)(h / 60) switch
        {
            0 => (c, x, 0d),
            1 => (x, c, 0d),
            2 => (0d, c, x),
            3 => (0d, x, c),
            4 => (x, 0d, c),
            _ => (c, 0d, x),
        };
        static byte B(double f) => (byte)Math.Round(Math.Clamp(f, 0, 1) * 255);
        return new Color(a, B(r + m), B(g + m), B(b + m));
    }
}

/// <summary>The last colours chosen, shared by every colour panel and kept between runs.</summary>
public static class RecentColours
{
    private const int Max = 10;
    private static List<string>? _list;

    private static string File => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NEXORA", "recent-colours.txt");

    public static IReadOnlyList<string> All => _list ??= Load();

    public static void Add(string hex)
    {
        var list = (List<string>)All;
        list.RemoveAll(c => string.Equals(c, hex, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, hex.ToUpperInvariant());
        if (list.Count > Max) list.RemoveRange(Max, list.Count - Max);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            System.IO.File.WriteAllLines(File, list);
        }
        catch { /* not worth stopping for */ }
    }

    private static List<string> Load()
    {
        try
        {
            if (System.IO.File.Exists(File))
                return System.IO.File.ReadAllLines(File).Where(l => ColourMath.TryParse(l, out _)).Take(Max).ToList();
        }
        catch { }
        return new List<string>();
    }
}

/// <summary>The square for saturation and brightness, or the strip for the hue.</summary>
public sealed class ColourPlane : Control
{
    private readonly bool _hueStrip;
    private bool _dragging;

    public ColourPlane(bool hueStrip)
    {
        _hueStrip = hueStrip;
        Cursor = new Cursor(StandardCursorType.Hand);
        ClipToBounds = false;
    }

    public double Hue { get; private set; }
    public double Sat { get; private set; }
    public double Val { get; private set; }

    /// <summary>Raised while the thumb is dragged.</summary>
    public event Action? Moved;

    public void Set(double h, double s, double v)
    {
        Hue = h; Sat = s; Val = v;
        InvalidateVisual();
    }

    public override void Render(DrawingContext ctx)
    {
        var r = new Rect(Bounds.Size);
        var round = _hueStrip ? 7 : 6;
        using (ctx.PushClip(new RoundedRect(r, round)))
        {
            if (_hueStrip)
            {
                var stops = new GradientStops();
                for (var i = 0; i <= 6; i++) stops.Add(new GradientStop(ColourMath.FromHsv(i * 60, 1, 1), i / 6.0));
                ctx.FillRectangle(new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative), GradientStops = stops }, r);
            }
            else
            {
                ctx.FillRectangle(new SolidColorBrush(ColourMath.FromHsv(Hue, 1, 1)), r);
                ctx.FillRectangle(new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Colors.White, 0), new GradientStop(Color.FromArgb(0, 255, 255, 255), 1) },
                }, r);
                ctx.FillRectangle(new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Color.FromArgb(0, 0, 0, 0), 0), new GradientStop(Colors.Black, 1) },
                }, r);
            }
        }

        Point at = _hueStrip
            ? new Point(Hue / 360 * r.Width, r.Height / 2)
            : new Point(Sat * r.Width, (1 - Val) * r.Height);
        var fill = new SolidColorBrush(_hueStrip ? ColourMath.FromHsv(Hue, 1, 1) : ColourMath.FromHsv(Hue, Sat, Val));
        var radius = _hueStrip ? r.Height / 2 + 1 : 8;
        ctx.DrawEllipse(fill, new Pen(Brushes.White, 2.5), at, radius, radius);
        ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), 1), at, radius + 1.5, radius + 1.5);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragging = true;
        e.Pointer.Capture(this);
        Take(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragging) Take(e.GetPosition(this));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragging = false;
        e.Pointer.Capture(null);
    }

    private void Take(Point p)
    {
        var w = Math.Max(1, Bounds.Width);
        var h = Math.Max(1, Bounds.Height);
        if (_hueStrip) Hue = Math.Clamp(p.X / w, 0, 0.9999) * 360;
        else
        {
            Sat = Math.Clamp(p.X / w, 0, 1);
            Val = 1 - Math.Clamp(p.Y / h, 0, 1);
        }
        InvalidateVisual();
        Moved?.Invoke();
    }
}

/// <summary>
/// The colour panel: drag in the square and along the rainbow, type a code, take one of the ready
/// colours or a recent one, or pick any colour off the screen with the eyedropper.
/// </summary>
public sealed class ColourPanel : UserControl
{
    /// <summary>Ready colours: white to black, then the colours churches use most.</summary>
    public static readonly string[] Presets =
    {
        "#FFFFFF", "#E6E6E6", "#B3B3B3", "#808080", "#4D4D4D", "#262626", "#0C0C0E", "#000000",
        "#E2BE76", "#F4D03F", "#F39C12", "#E74C3C", "#C0392B", "#8E1B3A", "#E91E63", "#9B59B6",
        "#5B2C83", "#1B2B4A", "#0B1426", "#1E3A66", "#2E86DE", "#5AA9F0", "#1ABC9C", "#27AE60",
    };

    private readonly ColourPlane _square = new(false) { Height = 160 };
    private readonly ColourPlane _strip = new(true) { Height = 14 };
    private readonly Border _was = new() { Width = 26, Height = 30, CornerRadius = new CornerRadius(6, 0, 0, 6) };
    private readonly Border _now = new() { Width = 26, Height = 30, CornerRadius = new CornerRadius(0, 6, 6, 0) };
    private readonly TextBox _hex = new() { Width = 116, FontSize = 13, MinHeight = 30, Padding = new Thickness(8, 5), Watermark = "#RRGGBB" };
    private readonly WrapPanel _recent = new() { ItemSpacing = 6, LineSpacing = 6 };
    private readonly TextBlock _recentLabel;
    private readonly Button _dropper;
    private readonly string _original;
    private bool _quiet;

    public ColourPanel(string? start)
    {
        _original = ColourMath.TryParse(start, out var c) ? ColourMath.Hex(c) : "#FFFFFF";
        Current = _original;
        Width = 250;

        _hex.FontFamily = Res<FontFamily>("FontMono") ?? FontFamily.Default;
        _hex.LostFocus += (_, _) => TypeIn();
        _hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) { TypeIn(); e.Handled = true; } };

        _square.Moved += FromPlanes;
        _strip.Moved += FromPlanes;

        _was.Background = new SolidColorBrush(ParseOr(_original));
        _was.Cursor = new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(_was, "Go back to the colour you had");
        _was.PointerPressed += (_, e) => { Use(_original); e.Handled = true; };
        ToolTip.SetTip(_now, "The new colour");

        _dropper = new Button
        {
            Width = 34, Height = 30, Padding = new Thickness(0), CornerRadius = new CornerRadius(6),
            Content = new Icon { Kind = "pipette", Width = 16, Height = 16 },
            IsVisible = ScreenColourPicker.IsAvailable,
        };
        ToolTip.SetTip(_dropper, "Pick a colour from anywhere on the screen (Esc to stop)");
        _dropper.Click += async (_, _) => await PickFromScreen();

        var presets = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach (var p in Presets) presets.Children.Add(Chip(p));

        _recentLabel = Label("RECENT");
        RefreshRecent();

        var top = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { new StackPanel { Orientation = Orientation.Horizontal, Children = { _was, _now } }, _hex, _dropper },
        };

        Content = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                _square,
                _strip,
                top,
                Label("COLOURS"),
                presets,
                _recentLabel,
                _recent,
            },
        };
        Show(_original, fromTyping: false);
    }

    /// <summary>The colour now chosen, as "#RRGGBB".</summary>
    public string Current { get; private set; }

    /// <summary>Raised whenever the colour changes, while dragging too.</summary>
    public event Action<string>? ColourChanged;

    /// <summary>Remembers the colour in the recent list. Call when the panel closes.</summary>
    public void Remember()
    {
        if (!string.Equals(Current, _original, StringComparison.OrdinalIgnoreCase)) RecentColours.Add(Current);
    }

    public void Use(string hex)
    {
        if (!ColourMath.TryParse(hex, out var c)) return;
        Show(ColourMath.Hex(c), fromTyping: false);
        Raise();
    }

    private async Task PickFromScreen()
    {
        var top = TopLevel.GetTopLevel(this);
        var picked = await ScreenColourPicker.PickAsync(top);
        if (picked is { } c) Use(ColourMath.Hex(c));
    }

    private void TypeIn()
    {
        if (_quiet) return;
        if (!ColourMath.TryParse(_hex.Text, out var c)) { _hex.Text = Current; return; }
        var hex = ColourMath.Hex(c);
        if (string.Equals(hex, Current, StringComparison.OrdinalIgnoreCase)) return;
        Show(hex, fromTyping: true);
        Raise();
    }

    private void FromPlanes()
    {
        var c = ColourMath.FromHsv(_strip.Hue, _square.Sat, _square.Val);
        _square.Set(_strip.Hue, _square.Sat, _square.Val);
        Current = ColourMath.Hex(c);
        _quiet = true;
        _hex.Text = Current;
        _quiet = false;
        _now.Background = new SolidColorBrush(c);
        Raise();
    }

    private void Show(string hex, bool fromTyping)
    {
        Current = hex;
        var c = ParseOr(hex);
        var (h, s, v) = ColourMath.ToHsv(c);
        // Greys have no hue: keep the rainbow where it was so the square does not jump to red.
        if (s == 0 || v == 0) h = _strip.Hue;
        _square.Set(h, s, v);
        _strip.Set(h, s, v);
        _now.Background = new SolidColorBrush(c);
        if (!fromTyping)
        {
            _quiet = true;
            _hex.Text = hex;
            _quiet = false;
        }
    }

    private void Raise() => ColourChanged?.Invoke(Current);

    private void RefreshRecent()
    {
        _recent.Children.Clear();
        foreach (var r in RecentColours.All) _recent.Children.Add(Chip(r));
        _recentLabel.IsVisible = _recent.IsVisible = RecentColours.All.Count > 0;
    }

    private Control Chip(string hex)
    {
        var b = new Border
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(ParseOr(hex)),
            BorderBrush = Res<IBrush>("Line2") ?? Brushes.Gray, BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        ToolTip.SetTip(b, hex);
        b.PointerPressed += (_, e) => { Use(hex); e.Handled = true; };
        return b;
    }

    private TextBlock Label(string text) => new()
    {
        Text = text, FontSize = 10.5, FontWeight = FontWeight.Bold, LetterSpacing = 1.2,
        Foreground = Res<IBrush>("Text3") ?? Brushes.Gray, Margin = new Thickness(0, 2, 0, -4),
    };

    private static Color ParseOr(string hex) => ColourMath.TryParse(hex, out var c) ? c : Colors.White;

    private static T? Res<T>(string key) where T : class =>
        Application.Current?.TryGetResource(key, Application.Current.ActualThemeVariant, out var v) == true ? v as T : null;
}

/// <summary>
/// A colour box: the swatch opens the colour panel, the code can be typed, and the eyedropper takes a
/// colour off the screen in one go.
/// </summary>
public sealed class ColourField : UserControl
{
    public static readonly StyledProperty<string?> ColourProperty =
        AvaloniaProperty.Register<ColourField, string?>(nameof(Colour), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    private readonly TextBox _text = new() { Classes = { "hex" }, Padding = new Thickness(36, 5, 30, 5) };
    private readonly Border _swatch = new() { Width = 20, Height = 20, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1) };
    private readonly Button _open;
    private readonly Button _dropper;
    private Flyout? _flyout;
    private bool _quiet;

    public ColourField()
    {
        _swatch.BorderBrush = Res("Line2");
        _open = new Button
        {
            Padding = new Thickness(0), Margin = new Thickness(5, 0, 0, 0), Width = 26, Height = 26,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(6),
            Content = _swatch, Cursor = new Cursor(StandardCursorType.Hand),
        };
        ToolTip.SetTip(_open, "Choose a colour");
        _open.Click += (_, _) => OpenPanel();

        _dropper = new Button
        {
            Padding = new Thickness(0), Margin = new Thickness(0, 0, 3, 0), Width = 24, Height = 24,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(5),
            Content = new Icon { Kind = "pipette", Width = 14, Height = 14, Foreground = Res("Text2") },
            Cursor = new Cursor(StandardCursorType.Hand),
            IsVisible = ScreenColourPicker.IsAvailable,
        };
        ToolTip.SetTip(_dropper, "Pick a colour from the screen");
        _dropper.Click += async (_, _) =>
        {
            var picked = await ScreenColourPicker.PickAsync(TopLevel.GetTopLevel(this));
            if (picked is { } c)
            {
                var hex = ColourMath.Hex(c);
                Colour = hex;
                RecentColours.Add(hex);
            }
        };
        FitDropper();

        _text.LostFocus += (_, _) => Commit();
        _text.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
        _text.TextChanged += (_, _) =>
        {
            // Show the swatch as soon as the code is a real colour, without waiting for Enter.
            if (!_quiet && ColourMath.TryParse(_text.Text, out var c)) _swatch.Background = new SolidColorBrush(c);
        };

        Content = new Panel { Children = { _text, _open, _dropper } };
        Sync();
    }

    public string? Colour
    {
        get => GetValue(ColourProperty);
        set => SetValue(ColourProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ColourProperty) Sync();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        FitDropper();
    }

    /// <summary>Small boxes keep their room for the code; their eyedropper is inside the colour panel.</summary>
    private void FitDropper()
    {
        var show = ScreenColourPicker.IsAvailable && (Bounds.Width == 0 || Bounds.Width >= 140);
        _dropper.IsVisible = show;
        _text.Padding = new Thickness(34, 5, show ? 30 : 6, 5);
    }

    /// <summary>Opens the colour panel under the box.</summary>
    public void OpenPanel()
    {
        var panel = new ColourPanel(Colour);
        panel.ColourChanged += hex => Colour = hex;
        _flyout = new Flyout { Content = panel, Placement = PlacementMode.BottomEdgeAlignedLeft, ShowMode = FlyoutShowMode.Standard };
        _flyout.Closed += (_, _) => panel.Remember();
        _flyout.ShowAt(this);
    }

    private void Commit()
    {
        if (ColourMath.TryParse(_text.Text, out var c))
        {
            var hex = ColourMath.Hex(c);
            if (!string.Equals(hex, Colour, StringComparison.OrdinalIgnoreCase)) Colour = hex;
            else Sync();
        }
        else Sync();
    }

    private void Sync()
    {
        _quiet = true;
        _text.Text = Colour ?? "";
        _quiet = false;
        _swatch.Background = ColourMath.TryParse(Colour, out var c) ? new SolidColorBrush(c) : Brushes.Transparent;
    }

    private static IBrush? Res(string key) =>
        Application.Current?.TryGetResource(key, Application.Current.ActualThemeVariant, out var v) == true ? v as IBrush : null;
}
