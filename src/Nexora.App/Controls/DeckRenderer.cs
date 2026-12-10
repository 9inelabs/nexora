using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Nexora.Core.Model;
using Path = Avalonia.Controls.Shapes.Path;

namespace Nexora.App.Controls;

/// <summary>
/// Draws a Presentations slide: the same code for the editor, the thumbnails, the previews and the screens, so what
/// the operator lays out is exactly what the LED wall and the stream show.
/// </summary>
public static class DeckRenderer
{
    /// <summary>
    /// A slide on a screen of another shape: the slide fits whole, and its background fills the rest. It plays its own
    /// transition and animations.
    /// </summary>
    public static Control OnScreen(PresentationShow show, double screenW, double screenH, bool live = true) =>
        new SlidePlayer(show, screenW, screenH, live);

    /// <summary>The slide as it looks after <paramref name="step"/> clicks, standing still (Stage Monitor, presenter view).</summary>
    public static Panel AtStep(DeckSlide slide, DeckTheme theme, double w, double h, int step, bool live = false)
    {
        var stage = new SlideStage(slide, theme, w, h, live);
        stage.Apply(SlideMotion.Poses(slide, step, 1e12));
        return stage;
    }

    /// <summary>The slide at its own size in slide units (<paramref name="w"/> × <paramref name="h"/>).</summary>
    public static Panel Build(DeckSlide slide, DeckTheme theme, double w, double h, bool live = true)
    {
        var root = new Canvas { Width = w, Height = h, ClipToBounds = true, Background = Brush(slide.Background ?? theme.Background) };
        if (slide.BackgroundFile is { } bgFile && MediaImages.Get(bgFile) is { } bmp)
            root.Children.Add(new Image { Source = bmp, Stretch = Stretch.UniformToFill, Width = w, Height = h });
        foreach (var o in slide.Objects)
        {
            if (o.Hidden) continue;
            var c = Object(o, theme, w, h, live);
            if (c is null) continue;
            Place(c, o, w, h);
            root.Children.Add(c);
        }
        return root;
    }

    /// <summary>Puts an object's control in its box on the slide, turned and faded as set.</summary>
    public static void Place(Control c, SlideObject o, double w, double h)
    {
        var (x, y, bw, bh) = Box(o, w, h);
        c.Width = bw;
        c.Height = bh;
        Canvas.SetLeft(c, x);
        Canvas.SetTop(c, y);
        c.Opacity = o.Opacity;
        if (Math.Abs(o.Rotation) > 0.01)
        {
            c.RenderTransformOrigin = RelativePoint.Center;
            c.RenderTransform = new RotateTransform(o.Rotation);
        }
    }

    public static (double X, double Y, double W, double H) Box(SlideObject o, double w, double h) =>
        (o.X * w, o.Y * h, Math.Max(1, o.W * w), Math.Max(o.Kind == SlideObjectKind.Line ? 0 : 1, o.H * h));

    public static Control? Object(SlideObject o, DeckTheme theme, double w, double h, bool live)
    {
        var (_, _, bw, bh) = Box(o, w, h);
        return o.Kind switch
        {
            SlideObjectKind.Text => Words(o, o.Text, bw, bh),
            SlideObjectKind.Verse => Words(o, o.Text.Trim().Length > 0 ? o.Text : o.Data, bw, bh),
            SlideObjectKind.Shape => Shape(o, bw, bh),
            SlideObjectKind.Line => LineOf(o, bw, bh),
            SlideObjectKind.Picture => Picture(o, bw, bh),
            SlideObjectKind.Video => Video(o, bw, bh, live),
            SlideObjectKind.Table => Table(o, theme, bw, bh),
            SlideObjectKind.QrCode => Qr(o, bw, bh),
            SlideObjectKind.Clock => live ? new LiveWords(o, bw, bh, () => DateTime.Now.ToString("h:mm")) : Words(o, DateTime.Now.ToString("h:mm"), bw, bh),
            SlideObjectKind.Countdown => live ? new LiveWords(o, bw, bh, () => CountdownText(o.Data, DateTime.Now)) : Words(o, CountdownText(o.Data, DateTime.Now), bw, bh),
            _ => null,
        };
    }

    /// <summary>"mm:ss" to a time today ("10:30"), or 0:00 once it has passed.</summary>
    public static string CountdownText(string at, DateTime now)
    {
        if (!TimeOnly.TryParse(at, System.Globalization.CultureInfo.InvariantCulture, out var t)) return "--:--";
        var target = now.Date + t.ToTimeSpan();
        var left = target - now;
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        return left.TotalHours >= 1 ? $"{(int)left.TotalHours}:{left.Minutes:00}:{left.Seconds:00}" : $"{left.Minutes}:{left.Seconds:00}";
    }

    // ---------- Words ----------

    public static TextBlock TextOf(SlideObject o, string text) => new()
    {
        Text = o.Caps ? text.ToUpperInvariant() : text,
        FontFamily = ScriptureRenderer.Font(o.Font),
        FontSize = o.FontSize,
        FontWeight = o.Bold ? FontWeight.Bold : FontWeight.Normal,
        FontStyle = o.Italic ? FontStyle.Italic : FontStyle.Normal,
        TextDecorations = o.Underline ? TextDecorations.Underline : null,
        Foreground = Brush(o.Colour),
        LineHeight = o.FontSize * o.LineHeight,
        LetterSpacing = o.LetterSpacing,
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = o.Align switch { "center" => TextAlignment.Center, "right" => TextAlignment.Right, "justify" => TextAlignment.Justify, _ => TextAlignment.Left },
    };

    /// <summary>Words in a box: wrapped at the box's width, shrinking to fit when auto-fit is on.</summary>
    public static Control Words(SlideObject o, string text, double bw, double bh)
    {
        var tb = TextOf(o, text);
        var valign = o.VAlign switch { "middle" => VerticalAlignment.Center, "bottom" => VerticalAlignment.Bottom, _ => VerticalAlignment.Top };
        Control inner = new Border { Width = bw, Child = tb };
        if (o.AutoFit)
            inner = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = inner, VerticalAlignment = valign, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = bw, MaxHeight = bh };
        else inner.VerticalAlignment = valign;
        return new Panel { ClipToBounds = !o.AutoFit ? false : true, Children = { inner } };
    }

    /// <summary>Words that change by themselves (the clock, a countdown), ticking every half second while on screen.</summary>
    private sealed class LiveWords : Panel
    {
        private readonly SlideObject _o;
        private readonly double _w, _h;
        private readonly Func<string> _text;
        private DispatcherTimer? _timer;
        private string _last = "";

        public LiveWords(SlideObject o, double w, double h, Func<string> text)
        {
            (_o, _w, _h, _text) = (o, w, h, text);
            Show();
        }

        private void Show()
        {
            var t = _text();
            if (t == _last) return;
            _last = t;
            Children.Clear();
            Children.Add(Words(_o, t, _w, _h));
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Render, (_, _) => Show());
            _timer.Start();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            _timer?.Stop();
            _timer = null;
            base.OnDetachedFromVisualTree(e);
        }
    }

    // ---------- Shapes and lines ----------

    public static Geometry? ShapeGeometry(ShapeKind kind) => kind switch
    {
        ShapeKind.Triangle => Geometry.Parse("M 0.5,0 L 1,1 L 0,1 Z"),
        ShapeKind.Diamond => Geometry.Parse("M 0.5,0 L 1,0.5 L 0.5,1 L 0,0.5 Z"),
        ShapeKind.Arrow => Geometry.Parse("M 0,0.3 L 0.62,0.3 L 0.62,0 L 1,0.5 L 0.62,1 L 0.62,0.7 L 0,0.7 Z"),
        ShapeKind.Star => Star(),
        _ => null,
    };

    private static Geometry Star()
    {
        var pts = new List<string>();
        for (var i = 0; i < 10; i++)
        {
            var r = i % 2 == 0 ? 0.5 : 0.2;
            var a = -Math.PI / 2 + i * Math.PI / 5;
            pts.Add(FormattableString.Invariant($"{0.5 + r * Math.Cos(a):0.####},{0.52 + r * Math.Sin(a):0.####}"));
        }
        return Geometry.Parse("M " + string.Join(" L ", pts) + " Z");
    }

    private static Control Shape(SlideObject o, double bw, double bh)
    {
        var fill = o.Fill is { } f ? Brush(f) : null;
        var stroke = o.Stroke is { } s && o.StrokeWidth > 0 ? Brush(s) : null;
        Control body = o.Shape switch
        {
            ShapeKind.Rectangle or ShapeKind.Rounded => new Border
            {
                Background = fill, BorderBrush = stroke, BorderThickness = new Thickness(stroke is null ? 0 : o.StrokeWidth),
                CornerRadius = new CornerRadius(o.Shape == ShapeKind.Rounded ? Math.Max(o.Corner, Math.Min(bw, bh) * 0.12) : o.Corner),
            },
            ShapeKind.Ellipse => new Ellipse { Fill = fill, Stroke = stroke, StrokeThickness = o.StrokeWidth },
            _ => new Path { Data = ShapeGeometry(o.Shape), Stretch = Stretch.Fill, Fill = fill, Stroke = stroke, StrokeThickness = o.StrokeWidth },
        };
        var panel = new Panel { Children = { body } };
        if (o.Text.Trim().Length > 0)
        {
            var pad = Math.Min(bw, bh) * 0.08;
            var words = Words(o, o.Text, Math.Max(1, bw - 2 * pad), Math.Max(1, bh - 2 * pad));
            words.Margin = new Thickness(pad);
            panel.Children.Add(words);
        }
        return panel;
    }

    private static Control LineOf(SlideObject o, double bw, double bh)
    {
        var brush = Brush(o.Stroke ?? o.Colour);
        var width = Math.Max(1, o.StrokeWidth > 0 ? o.StrokeWidth : 6);
        var canvas = new Canvas { ClipToBounds = false };
        var end = new Point(bw, bh);
        canvas.Children.Add(new Line { StartPoint = new Point(0, 0), EndPoint = end, Stroke = brush, StrokeThickness = width, StrokeLineCap = PenLineCap.Round });
        if (o.ArrowEnd)
        {
            var angle = Math.Atan2(bh, bw);
            var size = width * 4;
            Point P(double a) => new(end.X - size * Math.Cos(a), end.Y - size * Math.Sin(a));
            canvas.Children.Add(new Polygon { Points = [end, P(angle - 0.45), P(angle + 0.45)], Fill = brush });
        }
        return canvas;
    }

    // ---------- Pictures, video, tables, QR codes ----------

    private static Stretch StretchOf(PictureFit fit) => fit switch { PictureFit.Whole => Stretch.Uniform, PictureFit.Stretch => Stretch.Fill, _ => Stretch.UniformToFill };

    private static Control Picture(SlideObject o, double bw, double bh)
    {
        if (MediaImages.Get(o.File) is not { } bmp) return Missing("Picture", o.File);
        var img = new Image { Source = bmp, Stretch = StretchOf(o.Fit), Width = bw, Height = bh };
        return Framed(img, o);
    }

    private static Control Framed(Control inner, SlideObject o)
    {
        var stroke = o.Stroke is { } s && o.StrokeWidth > 0 ? Brush(s) : null;
        return new Border
        {
            CornerRadius = new CornerRadius(o.Corner), ClipToBounds = true, Child = inner,
            BorderBrush = stroke, BorderThickness = new Thickness(stroke is null ? 0 : o.StrokeWidth),
        };
    }

    private static Control Video(SlideObject o, double bw, double bh, bool live)
    {
        // On a screen the output window plays the video (muted, looping); previews show its still.
        if (live && ScriptureRenderer.VideoLoop?.Invoke(o.File) is { } loop)
            return Framed(new Viewbox { Stretch = StretchOf(o.Fit), Child = loop, Width = bw, Height = bh }, o);
        if (o.File is { } f && MediaImages.Get(System.IO.Path.ChangeExtension(f, ".jpg")) is { } still)
            return Framed(new Panel
            {
                Children =
                {
                    new Image { Source = still, Stretch = StretchOf(o.Fit), Width = bw, Height = bh },
                    new Border
                    {
                        Width = 64, Height = 64, CornerRadius = new CornerRadius(32), Background = Brush("#99000000"),
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                        Child = new Path { Data = Geometry.Parse("M 0,0 L 18,11 L 0,22 Z"), Fill = Brushes.White, Margin = new Thickness(25, 21, 0, 0) },
                    },
                },
            }, o);
        return Framed(new Border
        {
            Background = Brush("#1C1F26"),
            Child = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Spacing = 12,
                Children =
                {
                    new Path { Data = Geometry.Parse("M 0,0 L 36,22 L 0,44 Z"), Fill = Brush("#A4A7AE"), HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = o.File ?? "Choose a video", FontFamily = ScriptureRenderer.Font("Manrope"), FontSize = 26, Foreground = Brush("#A4A7AE"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap },
                },
            },
        }, o);
    }

    private static Control Missing(string what, string? file) => new Border
    {
        Background = Brush("#262A33"),
        BorderBrush = Brush("#4A4E58"), BorderThickness = new Thickness(3),
        Child = new TextBlock
        {
            Text = file is null ? $"Add a {what.ToLowerInvariant()}" : $"{what} not on this PC yet:\n{file}",
            FontFamily = ScriptureRenderer.Font("Manrope"), FontSize = 28, Foreground = Brush("#A4A7AE"),
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16),
        },
    };

    private static Control Table(SlideObject o, DeckTheme theme, double bw, double bh)
    {
        var rows = o.Rows is { Count: > 0 } r ? r : [["Heading", "Heading"], ["", ""]];
        var cols = Math.Max(1, rows.Max(x => x.Count));
        var grid = new Grid { Width = bw };
        for (var c = 0; c < cols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        var line = Brush(o.Stroke ?? "#3A3D44");
        var lineW = o.StrokeWidth > 0 ? o.StrokeWidth : 2;
        for (var ri = 0; ri < rows.Count; ri++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var c = 0; c < cols; c++)
            {
                var header = ri == 0;
                var text = c < rows[ri].Count ? rows[ri][c] : "";
                var cell = new Border
                {
                    Background = header ? Brush(o.Fill ?? theme.Accent) : ri % 2 == 0 ? Brush("#14FFFFFF") : null,
                    BorderBrush = line, BorderThickness = new Thickness(0, 0, c < cols - 1 ? lineW : 0, lineW),
                    Padding = new Thickness(o.FontSize * 0.5, o.FontSize * 0.3),
                    Child = new TextBlock
                    {
                        Text = text, FontFamily = ScriptureRenderer.Font(o.Font), FontSize = o.FontSize,
                        FontWeight = header || o.Bold ? FontWeight.Bold : FontWeight.Normal,
                        Foreground = header ? Brush(Contrast(o.Fill ?? theme.Accent)) : Brush(o.Colour),
                        TextWrapping = TextWrapping.Wrap,
                        TextAlignment = o.Align switch { "center" => TextAlignment.Center, "right" => TextAlignment.Right, _ => TextAlignment.Left },
                    },
                };
                Grid.SetRow(cell, ri);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }
        return new Viewbox
        {
            Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left,
            MaxWidth = bw, MaxHeight = bh,
            Child = new Border { CornerRadius = new CornerRadius(o.Corner), ClipToBounds = true, Child = grid },
        };
    }

    private static readonly Dictionary<string, Geometry?> QrCache = new();

    private static Control Qr(SlideObject o, double bw, double bh)
    {
        var data = o.Data.Trim();
        if (data.Length == 0) return Missing("QR code link", null);
        Geometry? geo;
        lock (QrCache)
        {
            if (!QrCache.TryGetValue(data, out geo))
            {
                geo = QrGeometry(data);
                if (QrCache.Count > 64) QrCache.Clear();
                QrCache[data] = geo;
            }
        }
        if (geo is null) return Missing("QR code (link too long)", null);
        var side = Math.Min(bw, bh);
        return new Border
        {
            Background = Brush(o.Fill ?? "#FFFFFF"), CornerRadius = new CornerRadius(o.Corner),
            Width = side, Height = side, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(side * 0.06),
            Child = new Path { Data = geo, Fill = Brush(o.Colour is "#F7F5EF" or "#FFFFFF" ? "#000000" : o.Colour), Stretch = Stretch.Uniform },
        };
    }

    /// <summary>The dark squares of a QR code, one unit each.</summary>
    public static Geometry? QrGeometry(string data)
    {
        try
        {
            using var gen = new QRCoder.QRCodeGenerator();
            using var code = gen.CreateQrCode(data, QRCoder.QRCodeGenerator.ECCLevel.M);
            var m = code.ModuleMatrix;
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                // QRCoder adds a quiet zone of 4 modules; the white border plays that part.
                var n = m.Count;
                for (var y = 4; y < n - 4; y++)
                for (var x = 4; x < n - 4; x++)
                {
                    if (!m[y][x]) continue;
                    ctx.BeginFigure(new Point(x - 4, y - 4), true);
                    ctx.LineTo(new Point(x - 3, y - 4));
                    ctx.LineTo(new Point(x - 3, y - 3));
                    ctx.LineTo(new Point(x - 4, y - 3));
                    ctx.EndFigure(true);
                }
            }
            return g;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // ---------- Helpers ----------

    public static IBrush Brush(string hex)
    {
        try { return new SolidColorBrush(Color.Parse(hex)); }
        catch (FormatException) { return Brushes.Transparent; }
    }

    /// <summary>Black or white, whichever reads on this colour.</summary>
    public static string Contrast(string hex)
    {
        try
        {
            var c = Color.Parse(hex);
            return 0.299 * c.R + 0.587 * c.G + 0.114 * c.B > 150 ? "#14161C" : "#FFFFFF";
        }
        catch (FormatException) { return "#FFFFFF"; }
    }
}
