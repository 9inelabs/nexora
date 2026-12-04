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
/// The stage layout editor: the Stage Monitor as it looks now, with its boxes on top. Drag a box to move it,
/// drag its corner to size it, and pick a box to change its text size. Save sends it to every stage monitor.
/// </summary>
public sealed class StageEditorWindow : Window
{
    private const double CanvasW = 960, CanvasH = 540;

    private readonly List<StageBox> _boxes;
    private readonly ScreenView _preview;
    private readonly Canvas _overlay;
    private readonly StackPanel _selectedPanel;
    private readonly TextBlock _selectedName;
    private readonly Slider _scale;
    private readonly TextBox _note;
    private readonly TextBlock _status;
    private int _selected = -1;
    private bool _loading;

    // Dragging
    private int _dragIndex = -1;
    private bool _resizing;
    private Point _dragStart;
    private StageBox? _dragFrom;

    public StageEditorWindow()
    {
        Title = "NEXORA · Stage Monitor layout";
        Width = 1320;
        Height = 700;
        MinWidth = 1000;
        MinHeight = 560;
        Background = (IBrush?)Application.Current?.FindResource("Ground") ?? Brushes.Black;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var live = AppServices.Instance.Live;
        _boxes = live.StageLayout.Boxes is { Count: > 0 } b ? b.ToList() : StagePresets.All[0].Boxes.ToList();

        _preview = new ScreenView { Kind = ScreenKind.Stage, Animate = false, ScreenName = StageScreen()?.Name ?? "Stage Monitor", Branding = live.Info?.Branding };
        _overlay = new Canvas { Width = CanvasW, Height = CanvasH, Background = Brushes.Transparent };
        _overlay.PointerPressed += OnPressed;
        _overlay.PointerMoved += OnMoved;
        _overlay.PointerReleased += (_, e) => { _dragIndex = -1; e.Pointer.Capture(null); };

        var stage = new Panel { Width = CanvasW, Height = CanvasH, Children = { _preview, _overlay } };
        var left = new Border
        {
            CornerRadius = new CornerRadius(10), ClipToBounds = true, BorderThickness = new Thickness(1.5),
            BorderBrush = (IBrush?)Application.Current?.FindResource("Line") ?? Brushes.Gray,
            Child = new Viewbox { Stretch = Stretch.Uniform, Child = stage },
            VerticalAlignment = VerticalAlignment.Top,
        };

        // Right: presets, add a box, the picked box, save.
        var presets = new ComboBox { ItemsSource = StagePresets.All.Select(p => p.Name).ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var usePreset = new Button { Content = "Start from this", Classes = { "small" } };
        usePreset.Click += (_, _) =>
        {
            if (presets.SelectedIndex < 0) return;
            _boxes.Clear();
            _boxes.AddRange(StagePresets.All[presets.SelectedIndex].Boxes);
            Select(-1);
            Refresh();
        };
        var kinds = Enum.GetValues<StageBoxKind>();
        var addKind = new ComboBox { ItemsSource = kinds.Select(StageBox.Name).ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var add = new Button { Content = "Add box", Classes = { "small" } };
        add.Click += (_, _) =>
        {
            var kind = kinds[Math.Max(0, addKind.SelectedIndex)];
            _boxes.Add(new StageBox(kind, 0.3, 0.35, 0.4, 0.25, 1, kind == StageBoxKind.Notes ? "Note" : null));
            Select(_boxes.Count - 1);
            Refresh();
        };

        _selectedName = new TextBlock { Classes = { "h3" } };
        _scale = new Slider { Minimum = 0.4, Maximum = 2.5, Value = 1 };
        _scale.PropertyChanged += (_, e) =>
        {
            if (e.Property != Avalonia.Controls.Primitives.RangeBase.ValueProperty || _loading || _selected < 0) return;
            _boxes[_selected] = _boxes[_selected] with { Scale = Math.Round(_scale.Value, 2) };
            Refresh();
        };
        _note = new TextBox { Watermark = "Words for this note", MaxLength = 200, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60 };
        _note.TextChanged += (_, _) =>
        {
            if (_loading || _selected < 0 || _boxes[_selected].Kind != StageBoxKind.Notes) return;
            _boxes[_selected] = _boxes[_selected] with { Text = _note.Text };
            Refresh();
        };
        var remove = new Button { Content = "Remove box", Classes = { "small", "takedown" } };
        remove.Click += (_, _) =>
        {
            if (_selected < 0) return;
            _boxes.RemoveAt(_selected);
            Select(-1);
            Refresh();
        };
        _selectedPanel = new StackPanel
        {
            Spacing = 8,
            IsVisible = false,
            Children =
            {
                _selectedName,
                new TextBlock { Text = "Text size", Classes = { "label" } },
                _scale,
                _note,
                remove,
            },
        };

        var classic = new Button { Content = "Use the classic layout", Classes = { "link", "small" } };
        classic.Click += async (_, _) => await SaveAsync(null);
        var save = new Button { Content = "Save layout", Classes = { "primary" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        save.Click += async (_, _) => await SaveAsync(_boxes.Select(x => x.Clamped()).ToList());
        _status = new TextBlock { Classes = { "faint", "small" }, TextWrapping = TextWrapping.Wrap };

        var right = new StackPanel
        {
            Spacing = 10,
            Width = 300,
            Children =
            {
                new TextBlock { Text = "Stage Monitor layout", Classes = { "h2" } },
                new TextBlock
                {
                    Text = "Drag a box to move it. Drag its bottom-right corner to size it. Words shrink to fit their box.",
                    Classes = { "faint", "small" }, TextWrapping = TextWrapping.Wrap,
                },
                new TextBlock { Text = "Ready-made layouts", Classes = { "label" } },
                presets,
                usePreset,
                new Border { Classes = { "hairline" }, Margin = new Thickness(0, 4) },
                new TextBlock { Text = "Add a box", Classes = { "label" } },
                addKind,
                add,
                new Border { Classes = { "hairline" }, Margin = new Thickness(0, 4) },
                _selectedPanel,
                save,
                classic,
                _status,
            },
        };

        Content = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,20,Auto"),
            Margin = new Thickness(20),
            Children = { left, right.Also(r => Grid.SetColumn(r, 2)) },
        };

        live.PropertyChanged += OnLive;
        Closed += (_, _) => live.PropertyChanged -= OnLive;
        Refresh();
    }

    private static ScreenInfo? StageScreen() => AppServices.Instance.Live.Snapshot.Screens.FirstOrDefault(s => s.Kind == ScreenKind.Stage);

    private void OnLive(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LiveModel.Snapshot)) _preview.Frame = StageScreen() is { } s ? AppServices.Instance.Live.Snapshot.FrameFor(s.Id) : null;
    }

    private async Task SaveAsync(List<StageBox>? boxes)
    {
        var live = AppServices.Instance.Live;
        if (live.Client is not { } c) { _status.Text = "Not connected to the Live Output PC."; return; }
        await c.SendAsync(new SaveStage(live.StageLayout with { Boxes = boxes }, live.SermonPoints));
        Close();
    }

    private void Select(int i)
    {
        _selected = i;
        _selectedPanel.IsVisible = i >= 0;
        if (i < 0) { Refresh(); return; }
        _loading = true;
        _selectedName.Text = StageBox.Name(_boxes[i].Kind);
        _scale.Value = _boxes[i].Scale;
        _note.IsVisible = _boxes[i].Kind == StageBoxKind.Notes;
        _note.Text = _boxes[i].Text ?? "";
        _loading = false;
        Refresh();
    }

    private void Refresh()
    {
        var live = AppServices.Instance.Live;
        _preview.StageLayout = live.StageLayout with { Boxes = _boxes.Select(b => b.Clamped()).ToList() };
        _preview.Frame = StageScreen() is { } s ? live.Snapshot.FrameFor(s.Id) : null;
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
                Background = new SolidColorBrush(Color.Parse(selected ? "#22E9C77E" : "#10FFFFFF")),
                CornerRadius = new CornerRadius(4),
                Child = new TextBlock
                {
                    Text = StageBox.Name(b.Kind), FontSize = 11, FontWeight = FontWeight.SemiBold, Margin = new Thickness(5, 3),
                    Foreground = accent, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                },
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
        // The top-most box under the pointer (handles first, so a corner always resizes).
        for (var i = _boxes.Count - 1; i >= 0; i--)
        {
            var b = _boxes[i].Clamped();
            double x = b.X * CanvasW, y = b.Y * CanvasH, w = b.W * CanvasW, h = b.H * CanvasH;
            var onHandle = p.X >= x + w - 16 && p.X <= x + w + 4 && p.Y >= y + h - 16 && p.Y <= y + h + 4;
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
        static double Snap(double v) => Math.Round(v * 100) / 100; // 1 % steps line boxes up easily
        _boxes[_dragIndex] = (_resizing
            ? start with { W = Snap(start.W + dx), H = Snap(start.H + dy) }
            : start with { X = Snap(start.X + dx), Y = Snap(start.Y + dy) }).Clamped();
        Refresh();
    }
}
