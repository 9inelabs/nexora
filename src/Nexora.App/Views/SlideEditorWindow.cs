using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Nexora.App.Controls;
using Nexora.Core.Model;

namespace Nexora.App.Views;

/// <summary>
/// The free slide editor for an announcement: text boxes anywhere on the slide, over its picture or theme
/// background. Drag a box to move it, drag its corner to size it; pick it to change its words and look.
/// </summary>
public sealed class SlideEditorWindow : Window
{
    private const double CanvasW = 960, CanvasH = 540;
    private static readonly (string Name, string Hex)[] Colours =
        [("White", "#FFFFFF"), ("Gold", "#E9C77E"), ("Light grey", "#C8CAD0"), ("Black", "#0C0C0E"), ("Sky", "#8EC5FF"), ("Rose", "#FF8FA3")];
    private static readonly string[] Aligns = ["left", "center", "right"];

    private readonly AnnouncementSlide _slide;
    private readonly ScriptureTheme _theme;
    private readonly List<SlideTextBox> _boxes;
    private readonly Panel _picture;
    private readonly Canvas _overlay;
    private readonly StackPanel _selectedPanel;
    private readonly TextBox _text;
    private readonly Slider _size;
    private readonly ComboBox _colour;
    private readonly ComboBox _align;
    private readonly CheckBox _bold;
    private int _selected = -1;
    private bool _loading;
    private int _dragIndex = -1;
    private bool _resizing;
    private Point _dragStart;
    private SlideTextBox? _dragStartBox;

    public bool Saved { get; private set; }
    public IReadOnlyList<SlideTextBox>? Result { get; private set; }

    public SlideEditorWindow(AnnouncementSlide slide, ScriptureTheme theme)
    {
        _slide = slide;
        _theme = theme;
        Title = "NEXORA · Design slide";
        Width = 1320;
        Height = 700;
        MinWidth = 1000;
        MinHeight = 560;
        Background = (IBrush?)Application.Current?.FindResource("Ground") ?? Brushes.Black;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _boxes = slide.Boxes is { Count: > 0 } b ? b.ToList() : StartFrom(slide);

        _picture = new Panel { Width = 1920, Height = 1080 };
        _overlay = new Canvas { Width = CanvasW, Height = CanvasH, Background = Brushes.Transparent };
        _overlay.PointerPressed += OnPressed;
        _overlay.PointerMoved += OnMoved;
        _overlay.PointerReleased += (_, e) => { _dragIndex = -1; e.Pointer.Capture(null); };
        var stage = new Panel
        {
            Width = CanvasW, Height = CanvasH,
            Children = { new Viewbox { Stretch = Stretch.Fill, Child = _picture }, _overlay },
        };
        var left = new Border
        {
            CornerRadius = new CornerRadius(10), ClipToBounds = true, BorderThickness = new Thickness(1.5),
            BorderBrush = (IBrush?)Application.Current?.FindResource("Line") ?? Brushes.Gray,
            Child = new Viewbox { Stretch = Stretch.Uniform, Child = stage }, VerticalAlignment = VerticalAlignment.Top,
        };

        var add = new Button { Content = "Add a text box", Classes = { "small" } };
        add.Click += (_, _) =>
        {
            _boxes.Add(new SlideTextBox("New text", 0.25, 0.4, 0.5, 0.2, 72));
            Select(_boxes.Count - 1);
        };

        _text = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 70, MaxLength = 600 };
        _text.TextChanged += (_, _) => Change(b => b with { Text = _text.Text ?? "" });
        _size = new Slider { Minimum = 20, Maximum = 220, Value = 72 };
        _size.PropertyChanged += (_, e) => { if (e.Property == Avalonia.Controls.Primitives.RangeBase.ValueProperty) Change(b => b with { FontSize = Math.Round(_size.Value) }); };
        _colour = new ComboBox { ItemsSource = Colours.Select(c => c.Name).ToList(), HorizontalAlignment = HorizontalAlignment.Stretch };
        _colour.SelectionChanged += (_, _) => { if (_colour.SelectedIndex >= 0) Change(b => b with { Color = Colours[_colour.SelectedIndex].Hex }); };
        _align = new ComboBox { ItemsSource = new[] { "Left", "Centre", "Right" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        _align.SelectionChanged += (_, _) => { if (_align.SelectedIndex >= 0) Change(b => b with { Align = Aligns[_align.SelectedIndex] }); };
        _bold = new CheckBox { Content = "Bold" };
        _bold.IsCheckedChanged += (_, _) => Change(b => b with { Bold = _bold.IsChecked == true });
        var remove = new Button { Content = "Remove this box", Classes = { "small", "takedown" } };
        remove.Click += (_, _) =>
        {
            if (_selected < 0) return;
            _boxes.RemoveAt(_selected);
            Select(-1);
        };
        _selectedPanel = new StackPanel
        {
            Spacing = 8, IsVisible = false,
            Children =
            {
                new TextBlock { Text = "Words", Classes = { "label" } }, _text,
                new TextBlock { Text = "Size", Classes = { "label" } }, _size,
                new TextBlock { Text = "Colour", Classes = { "label" } }, _colour,
                new TextBlock { Text = "Alignment", Classes = { "label" } }, _align,
                _bold, remove,
            },
        };

        var save = new Button { Content = "Use this design", Classes = { "primary" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        save.Click += (_, _) =>
        {
            Saved = true;
            Result = _boxes.Select(x => x.Clamped()).Where(x => x.Text.Trim().Length > 0).ToList();
            Close();
        };
        var plain = new Button { Content = "Go back to title and details", Classes = { "link", "small" } };
        plain.Click += (_, _) =>
        {
            Saved = true;
            Result = null;
            Close();
        };

        var right = new ScrollViewer
        {
            Width = 300,
            Content = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = "Design slide", Classes = { "h2" } },
                    new TextBlock
                    {
                        Text = "Drag a box to move it, and its bottom-right corner to size it. Click a box to change its words. Words shrink to fit their box.",
                        Classes = { "faint", "small" }, TextWrapping = TextWrapping.Wrap,
                    },
                    add,
                    new Border { Classes = { "hairline" }, Margin = new Thickness(0, 4) },
                    _selectedPanel,
                    save,
                    plain,
                    new TextBlock { Text = "Remember to press Save in Announcements afterwards.", Classes = { "faint", "small" }, TextWrapping = TextWrapping.Wrap },
                },
            },
        };

        Content = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,20,Auto"),
            Margin = new Thickness(20),
            Children = { left, right.Also(r => Grid.SetColumn(r, 2)) },
        };
        Refresh();
    }

    /// <summary>A first design from the slide's own title, date and details.</summary>
    private static List<SlideTextBox> StartFrom(AnnouncementSlide s)
    {
        var list = new List<SlideTextBox> { new(s.Title.Length > 0 ? s.Title : "Title", 0.08, 0.2, 0.84, 0.25, 110) };
        if (s.DateText.Length > 0) list.Add(new SlideTextBox(s.DateText, 0.08, 0.48, 0.84, 0.1, 54, "#E9C77E"));
        if (s.Details.Length > 0) list.Add(new SlideTextBox(s.Details, 0.12, 0.62, 0.76, 0.22, 44, "#FFFFFF", false));
        return list;
    }

    private void Change(Func<SlideTextBox, SlideTextBox> f)
    {
        if (_loading || _selected < 0) return;
        _boxes[_selected] = f(_boxes[_selected]);
        Refresh();
    }

    private void Select(int i)
    {
        _selected = i;
        _selectedPanel.IsVisible = i >= 0;
        if (i >= 0)
        {
            _loading = true;
            var b = _boxes[i];
            _text.Text = b.Text;
            _size.Value = b.FontSize;
            _colour.SelectedIndex = Array.FindIndex(Colours, c => c.Hex.Equals(b.Color, StringComparison.OrdinalIgnoreCase));
            _align.SelectedIndex = Math.Max(0, Array.IndexOf(Aligns, b.Align));
            _bold.IsChecked = b.Bold;
            _loading = false;
        }
        Refresh();
    }

    private void Refresh()
    {
        _picture.Children.Clear();
        _picture.Children.Add(OverlayRenderer.Announcement(_slide with { ImageOnly = false, Boxes = _boxes.Select(b => b.Clamped()).ToList() }, _theme));
        _overlay.Children.Clear();
        var accent = (IBrush?)Application.Current?.FindResource("Accent") ?? Brushes.Gold;
        for (var i = 0; i < _boxes.Count; i++)
        {
            var b = _boxes[i].Clamped();
            var selected = i == _selected;
            var rect = new Border
            {
                Width = b.W * CanvasW, Height = b.H * CanvasH,
                BorderBrush = selected ? accent : new SolidColorBrush(Color.Parse("#99E9C77E")),
                BorderThickness = new Thickness(selected ? 2.5 : 1.2),
                Background = new SolidColorBrush(Color.Parse(selected ? "#18E9C77E" : "#00000000")),
                CornerRadius = new CornerRadius(4),
            };
            Canvas.SetLeft(rect, b.X * CanvasW);
            Canvas.SetTop(rect, b.Y * CanvasH);
            _overlay.Children.Add(rect);
            var handle = new Rectangle { Width = 12, Height = 12, Fill = accent };
            Canvas.SetLeft(handle, (b.X + b.W) * CanvasW - 12);
            Canvas.SetTop(handle, (b.Y + b.H) * CanvasH - 12);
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
            var onHandle = p.X >= x + w - 16 && p.X <= x + w + 4 && p.Y >= y + h - 16 && p.Y <= y + h + 4;
            if (!onHandle && !(p.X >= x && p.X <= x + w && p.Y >= y && p.Y <= y + h)) continue;
            _dragIndex = i;
            _resizing = onHandle;
            _dragStart = p;
            _dragStartBox = b;
            e.Pointer.Capture(_overlay);
            Select(i);
            return;
        }
        Select(-1);
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_dragIndex < 0 || _dragStartBox is not { } start) return;
        var p = e.GetPosition(_overlay);
        double dx = (p.X - _dragStart.X) / CanvasW, dy = (p.Y - _dragStart.Y) / CanvasH;
        static double Snap(double v) => Math.Round(v * 100) / 100;
        _boxes[_dragIndex] = (_resizing
            ? start with { W = Snap(start.W + dx), H = Snap(start.H + dy) }
            : start with { X = Snap(start.X + dx), Y = Snap(start.Y + dy) }).Clamped();
        Refresh();
    }
}
