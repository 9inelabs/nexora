using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Nexora.App.Controls;
using Nexora.App.Services;
using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.App.Views;

/// <summary>
/// The layout editor: draw your own multi-view layout. Drag a box to move it and its corner to size it; boxes snap
/// to each other's edges. Set the gap, the corners, a border, what shows between the boxes and how terminals come
/// in, then save it with a name. It joins the layout buttons on every Live Output screen.
/// </summary>
public sealed class LayoutEditorWindow : Window
{
    private const double CanvasW = 960, CanvasH = 540;

    private readonly List<LayoutBox> _boxes;
    private readonly string? _id;
    private readonly ScreenView _preview;
    private readonly Canvas _overlay;
    private readonly TextBox _name;
    private readonly Slider _gap, _corner, _border;
    private readonly ComboBox _enter;
    private readonly TextBlock _status;
    private readonly Button _remove;
    private string _background, _borderColour;
    private int _selected = -1;

    private int _dragIndex = -1;
    private bool _resizing;
    private Point _dragStart;
    private LayoutBox? _dragFrom;

    public static IReadOnlyList<string> Backgrounds { get; } = ["#17181C", "#0C0C0E", "#000000", "#1D2433", "#2A2118", "#24182A", "#F2F2F0"];

    public LayoutEditorWindow(LayoutInfo? editing = null)
    {
        var start = editing ?? new LayoutInfo("", "My layout", LayoutInfo.Find("side")!.Boxes, Turns: false);
        _id = editing?.Id;
        _boxes = start.Boxes.ToList();
        _background = start.Background;
        _borderColour = start.BorderColour;

        Title = editing is null ? "NEXORA · New layout" : "NEXORA · Edit layout";
        Width = 1340;
        Height = 720;
        MinWidth = 1000;
        MinHeight = 580;
        Background = (IBrush?)Application.Current?.FindResource("Ground") ?? Brushes.Black;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var live = AppServices.Instance.Live;
        _preview = new ScreenView { Kind = ScreenKind.Audience, Animate = false, Branding = live.Info?.Branding, Shape = new Size(1920, 1080), Width = CanvasW, Height = CanvasH };
        _overlay = new Canvas { Width = CanvasW, Height = CanvasH, Background = Brushes.Transparent };
        _overlay.PointerPressed += OnPressed;
        _overlay.PointerMoved += OnMoved;
        _overlay.PointerReleased += (_, e) => { _dragIndex = -1; e.Pointer.Capture(null); Refresh(); };

        var stage = new Panel { Width = CanvasW, Height = CanvasH, Children = { _preview, _overlay } };
        var left = new Border
        {
            CornerRadius = new CornerRadius(10), ClipToBounds = true, BorderThickness = new Thickness(1.5),
            BorderBrush = (IBrush?)Application.Current?.FindResource("Line") ?? Brushes.Gray,
            Child = new Viewbox { Stretch = Stretch.Uniform, Child = stage },
            VerticalAlignment = VerticalAlignment.Top,
        };

        _name = new TextBox { Text = start.Name, MaxLength = 40, Watermark = "Name, for example Sermon with notes" };

        var presets = new ComboBox { ItemsSource = LayoutInfo.BuiltIn.Select(p => p.Name).ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var usePreset = new Button { Content = "Start from this", Classes = { "small" } };
        usePreset.Click += (_, _) =>
        {
            if (presets.SelectedIndex < 0) return;
            var p = LayoutInfo.BuiltIn[presets.SelectedIndex];
            _boxes.Clear();
            _boxes.AddRange(p.Boxes);
            _gap!.Value = p.Gap;
            _corner!.Value = p.Corner;
            Select(-1);
        };

        var add = new Button { Content = "Add box", Classes = { "small" } };
        add.Click += (_, _) =>
        {
            if (_boxes.Count >= LayoutInfo.MaxBoxes) { _status!.Text = $"A layout can have up to {LayoutInfo.MaxBoxes} boxes."; return; }
            _boxes.Add(new LayoutBox(NextId(), 0.35, 0.35, 0.3, 0.3));
            Select(_boxes.Count - 1);
        };
        _remove = new Button { Content = "Remove box", Classes = { "small", "takedown" }, IsEnabled = false };
        _remove.Click += (_, _) =>
        {
            if (_selected < 0 || _boxes.Count <= 1) return;
            _boxes.RemoveAt(_selected);
            Select(-1);
        };

        _gap = SliderFor(0, 80, start.Gap);
        _corner = SliderFor(0, 80, start.Corner);
        _border = SliderFor(0, 20, start.Border);
        _enter = new ComboBox
        {
            ItemsSource = Enum.GetValues<LayoutEnter>().Select(LayoutInfo.EnterText).ToList(),
            SelectedIndex = (int)start.Enter, HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        _enter.SelectionChanged += (_, _) => Refresh();

        var save = new Button { Content = "Save layout", Classes = { "primary" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        save.Click += async (_, _) => await SaveAsync(delete: false);
        var delete = new Button { Content = "Delete this layout", Classes = { "link", "small" }, IsVisible = editing is not null };
        delete.Click += async (_, _) => await SaveAsync(delete: true);
        _status = new TextBlock { Classes = { "faint", "small" }, TextWrapping = TextWrapping.Wrap };

        var right = new StackPanel
        {
            Spacing = 8,
            Width = 320,
            Margin = new Thickness(0, 0, 16, 0),
            Children =
            {
                new TextBlock { Text = editing is null ? "New layout" : "Edit layout", Classes = { "h2" } },
                new TextBlock
                {
                    Text = "Drag a box to move it, and its bottom-right corner to size it. Boxes snap to each other's edges. The letters are the boxes you fill in the Layouts tab.",
                    Classes = { "faint", "small" }, TextWrapping = TextWrapping.Wrap,
                },
                new TextBlock { Text = "Name", Classes = { "label" } },
                _name,
                new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,8,Auto"),
                    Children = { presets, usePreset.Also(b => Grid.SetColumn(b, 2)) },
                },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { add, _remove } },
                new Border { Classes = { "hairline" }, Margin = new Thickness(0, 4) },
                Row("Gap", _gap),
                Row("Corners", _corner),
                Row("Border", _border),
                new TextBlock { Text = "Border colour", Classes = { "label" } },
                Swatches(BreakerInfo.Colours, () => _borderColour, c => _borderColour = c),
                new TextBlock { Text = "Between the boxes", Classes = { "label" } },
                Swatches(Backgrounds, () => _background, c => _background = c),
                new TextBlock { Text = "A terminal joining comes in by", Classes = { "label" } },
                _enter,
                new Border { Classes = { "hairline" }, Margin = new Thickness(0, 4) },
                save,
                delete,
                _status,
            },
        };

        Content = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,20,Auto"),
            Margin = new Thickness(20),
            Children = { left, new ScrollViewer { Content = right }.Also(r => Grid.SetColumn(r, 2)) },
        };
        Refresh();
    }

    private Slider SliderFor(double min, double max, double value)
    {
        var s = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = 2, IsSnapToTickEnabled = true };
        s.PropertyChanged += (_, e) =>
        {
            if (e.Property == Avalonia.Controls.Primitives.RangeBase.ValueProperty) Refresh();
        };
        return s;
    }

    private static Control Row(string label, Slider slider)
    {
        var value = new TextBlock { Classes = { "faint", "small" }, VerticalAlignment = VerticalAlignment.Center, MinWidth = 30, TextAlignment = TextAlignment.Right };
        value.Text = slider.Value.ToString("0");
        slider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Avalonia.Controls.Primitives.RangeBase.ValueProperty) value.Text = slider.Value.ToString("0");
        };
        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("70,*,Auto"),
            Children =
            {
                new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center },
                slider.Also(s => Grid.SetColumn(s, 1)),
                value.Also(v => Grid.SetColumn(v, 2)),
            },
        };
    }

    private Control Swatches(IReadOnlyList<string> colours, Func<string> get, Action<string> set)
    {
        var panel = new WrapPanel();
        var accent = (IBrush?)Application.Current?.FindResource("Accent") ?? Brushes.Gold;
        var dots = new List<(Border Dot, string Colour)>();
        void Mark()
        {
            foreach (var (dot, c) in dots) dot.BorderBrush = string.Equals(c, get(), StringComparison.OrdinalIgnoreCase) ? accent : Brushes.Transparent;
        }
        foreach (var c in colours)
        {
            var dot = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Margin = new Thickness(0, 0, 6, 6),
                BorderThickness = new Thickness(2.5), Cursor = new Cursor(StandardCursorType.Hand),
                Child = new Border { CornerRadius = new CornerRadius(10), Margin = new Thickness(2), Background = new SolidColorBrush(Color.Parse(c)), BorderBrush = new SolidColorBrush(Color.Parse("#33FFFFFF")), BorderThickness = new Thickness(1) },
            };
            dot.PointerPressed += (_, _) =>
            {
                set(c);
                Mark();
                Refresh();
            };
            dots.Add((dot, c));
            panel.Children.Add(dot);
        }
        Mark();
        return panel;
    }

    private string NextId()
    {
        for (var ch = 'a'; ch <= 'z'; ch++)
            if (_boxes.All(b => b.Id != ch.ToString())) return ch.ToString();
        return Guid.NewGuid().ToString("N")[..4];
    }

    /// <summary>The layout as it stands in the editor.</summary>
    public LayoutInfo Current => new LayoutInfo(
        _id ?? "", _name.Text ?? "", _boxes.Select(b => b.Clamped()).ToList(), _gap.Value, _corner.Value, _background, Turns: false,
        Border: _border.Value, BorderColour: _borderColour, Enter: (LayoutEnter)Math.Max(0, _enter.SelectedIndex)).Clamped();

    private async Task SaveAsync(bool delete)
    {
        var live = AppServices.Instance.Live;
        if (live.Client is not { } c) { _status.Text = "Not connected to the Live Output PC."; return; }
        var mine = (live.Library?.Layouts ?? []).Where(l => l.Id != _id).ToList();
        if (!delete)
        {
            if (_id is null && mine.Count >= LayoutInfo.MaxCustom) { _status.Text = $"You can keep up to {LayoutInfo.MaxCustom} layouts. Delete one first."; return; }
            var me = Current;
            var at = (live.Library?.Layouts ?? []).ToList().FindIndex(l => l.Id == _id);
            if (at >= 0 && at <= mine.Count) mine.Insert(at, me); else mine.Add(me);
        }
        await c.SendAsync(new SaveLayouts(mine));
        Close();
    }

    private void Select(int i)
    {
        _selected = i;
        _remove.IsEnabled = i >= 0 && _boxes.Count > 1;
        Refresh();
    }

    /// <summary>The preview shows the layout with what the terminals send now, so it can be judged as the audience will see it.</summary>
    private void Refresh()
    {
        if (_status is null) return;
        var live = AppServices.Instance.Live;
        var layout = Current;
        var sources = live.Snapshot.Sources.Where(s => s.Current is not null && Sections.Get(s.Section).Layer != Layer.Overlays).ToList();
        var slots = layout.Boxes.Select((b, i) =>
        {
            if (i >= sources.Count) return new LayoutSlot(b.Id, null);
            var s = sources[i];
            var def = Sections.Get(s.Section);
            return new LayoutSlot(b.Id, s.Key, new LayerItem(def.Layer, s.Key, s.Label, s.Section, s.Current!, true, 0));
        }).ToList();
        _preview.Frame = new ScreenFrame("editor", MasterMode.None, [], Layout: new ScreenLayout(layout, slots, 0));

        _overlay.Children.Clear();
        var accent = (IBrush?)Application.Current?.FindResource("Accent") ?? Brushes.Gold;
        for (var i = 0; i < layout.Boxes.Count; i++)
        {
            var b = layout.Boxes[i];
            var scale = CanvasW / 1920;
            var (x, y, w, h) = LayoutInfo.Place(b, layout.Gap * scale, CanvasW, CanvasH);
            var selected = i == _selected;
            var rect = new Border
            {
                Width = w, Height = h,
                BorderBrush = selected ? accent : new SolidColorBrush(Color.Parse("#99E9C77E")),
                BorderThickness = new Thickness(selected ? 2.5 : 1.2),
                Background = new SolidColorBrush(Color.Parse(selected ? "#22E9C77E" : "#08FFFFFF")),
                CornerRadius = new CornerRadius(Math.Min(layout.Corner * scale, Math.Min(w, h) / 2)),
                Child = new Border
                {
                    Background = new SolidColorBrush(Color.Parse("#D90C0C0E")), CornerRadius = new CornerRadius(4), Padding = new Thickness(7, 2),
                    Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = "Box " + (char)('A' + i), FontSize = 12, FontWeight = FontWeight.Bold, Foreground = accent },
                },
            };
            Canvas.SetLeft(rect, x);
            Canvas.SetTop(rect, y);
            _overlay.Children.Add(rect);
            var handle = new Rectangle { Width = 12, Height = 12, Fill = accent };
            Canvas.SetLeft(handle, x + w - 12);
            Canvas.SetTop(handle, y + h - 12);
            _overlay.Children.Add(handle);
        }
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        var p = e.GetPosition(_overlay);
        for (var i = _boxes.Count - 1; i >= 0; i--)
        {
            var b = _boxes[i].Clamped();
            double x = b.X * CanvasW, y = b.Y * CanvasH, w = b.W * CanvasW, h = b.H * CanvasH;
            var onHandle = p.X >= x + w - 18 && p.X <= x + w + 4 && p.Y >= y + h - 18 && p.Y <= y + h + 4;
            if (!onHandle && !(p.X >= x && p.X <= x + w && p.Y >= y && p.Y <= y + h)) continue;
            _dragIndex = i;
            _resizing = onHandle;
            _dragStart = p;
            _dragFrom = b;
            e.Pointer.Capture(_overlay);
            Select(i);
            return;
        }
        Select(-1);
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_dragIndex < 0 || _dragFrom is not { } start) return;
        var p = e.GetPosition(_overlay);
        double dx = (p.X - _dragStart.X) / CanvasW, dy = (p.Y - _dragStart.Y) / CanvasH;
        _boxes[_dragIndex] = (_resizing
            ? Snapped(start with { W = start.W + dx, H = start.H + dy }, _dragIndex, resize: true)
            : Snapped(start with { X = start.X + dx, Y = start.Y + dy }, _dragIndex, resize: false)).Clamped();
        Refresh();
    }

    /// <summary>Snaps to 1 % steps, and to the screen's edges and centre and the other boxes' edges when close.</summary>
    internal LayoutBox Snapped(LayoutBox b, int index, bool resize) => LayoutBox.Snap(b, _boxes.Where((_, i) => i != index).ToList(), resize);
}
