using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nexora.App.Controls;
using Nexora.App.Services;
using Nexora.App.ViewModels;
using Nexora.Core.Model;

namespace Nexora.App.Views;

/// <summary>
/// Presentations: the slide editor (slides on the left, the slide in the middle with notes underneath, the inspector on
/// the right) and the presenter view (the slide on screen, the next one, the notes and the timer).
/// </summary>
public sealed partial class PresentationsSectionView : UserControl
{
    private PresentationsSectionViewModel? _vm;
    private readonly Grid _root = new() { RowDefinitions = new RowDefinitions("Auto,*") };
    private readonly Panel _body = new();
    private Control? _editor;
    private Control? _presenter;

    // Editor parts
    private SlideCanvas? _canvas;
    private StackPanel? _rail;
    private ScrollViewer? _railScroll;
    private Border? _inspectorHost;
    private TextBox? _notes;
    private ComboBox? _deckPick;
    private TextBox? _title;
    private TextBlock? _saved;
    private Button? _undo, _redo, _show, _present;
    private TextBlock? _sizeChip;
    private string _inspectorKey = "";
    private int _tab;
    private bool _loadingNotes;

    private readonly DispatcherTimer _railTimer;
    private readonly DispatcherTimer _inspectorTimer;
    private readonly DispatcherTimer _clockTimer;
    private readonly Dictionary<string, (DeckSlide Slide, Control Thumb)> _thumbs = new();

    public PresentationsSectionView()
    {
        _railTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(160), DispatcherPriority.Background, (_, _) => { _railTimer!.Stop(); BuildRail(); });
        _inspectorTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(140), DispatcherPriority.Background, (_, _) => { _inspectorTimer!.Stop(); BuildInspector(force: true); });
        _clockTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => TickPresenter());
        _root.Children.Add(new AirStrip());
        Grid.SetRow(_body, 1);
        _root.Children.Add(_body);
        Content = _root;
        Margin = (Thickness?)Application.Current?.FindResource("PadPage") ?? new Thickness(16);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
        {
            _vm.Changed -= OnChanged;
            _vm.SelectionChanged -= OnSelection;
            _vm.StateChanged -= OnState;
            _vm.PreviewRequested -= OnPreview;
        }
        _vm = DataContext as PresentationsSectionViewModel;
        _body.Children.Clear();
        _editor = _presenter = null;
        _thumbs.Clear();
        if (_vm is null) return;
        _vm.Changed += OnChanged;
        _vm.SelectionChanged += OnSelection;
        _vm.StateChanged += OnState;
        _vm.PreviewRequested += OnPreview;
        BuildMode();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _clockTimer.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    private static IBrush Res(string key) => (IBrush?)Application.Current?.FindResource(key) ?? Brushes.Gray;

    private bool _presentingShown;

    private void BuildMode()
    {
        if (_vm is null) return;
        _body.Children.Clear();
        _presentingShown = _vm.Presenting;
        if (_vm.Presenting)
        {
            _presenter = BuildPresenter();
            _body.Children.Add(_presenter);
            _clockTimer.Start();
        }
        else
        {
            _clockTimer.Stop();
            _editor ??= BuildEditor();
            _body.Children.Add(_editor);
            OnChanged();
            OnSelection();
            OnState();
        }
    }

    // ---------- Events from the view model ----------

    private void OnPreview() => _canvas?.PlayPreview();

    private void OnChanged()
    {
        if (_vm is null) return;
        if (_vm.Presenting != _presentingShown) { BuildMode(); return; }
        if (_vm.Presenting) { RefreshPresenter(); return; }
        _canvas?.Refresh();
        _railTimer.Stop();
        _railTimer.Start();
        if (!FocusInInspector()) { _inspectorTimer.Stop(); _inspectorTimer.Start(); }
        if (_notes is not null && _notes.Text != (_vm.Slide?.Notes ?? "") && !_notes.IsFocused)
        {
            _loadingNotes = true;
            _notes.Text = _vm.Slide?.Notes ?? "";
            _loadingNotes = false;
        }
    }

    private void OnSelection()
    {
        if (_vm is null || _vm.Presenting) return;
        BuildInspector(force: false);
    }

    private void OnState()
    {
        if (_vm is null) return;
        if (_vm.Presenting != _presentingShown) { BuildMode(); return; }
        if (_vm.Presenting) { RefreshPresenter(); return; }
        if (_deckPick is not null)
        {
            var decks = _vm.Library.ToList();
            if (_vm.Deck is { } d && decks.All(x => x.Id != d.Id)) decks.Insert(0, d);
            _deckPick.ItemsSource = decks.Select(x => x.Id == _vm.Deck?.Id ? _vm.Deck! : x).ToList();
            _deckPick.SelectedItem = (_deckPick.ItemsSource as List<Deck>)?.FirstOrDefault(x => x.Id == _vm.Deck?.Id);
        }
        if (_title is not null && !_title.IsFocused) _title.Text = _vm.Deck?.Title ?? "";
        if (_saved is not null)
            _saved.Text = _vm.Deck is null ? "" : _vm.Dirty ? "Saving…" : "Saved for every PC";
        if (_undo is not null) _undo.IsEnabled = _vm.CanUndo;
        if (_redo is not null) _redo.IsEnabled = _vm.CanRedo;
        if (_sizeChip is not null)
        {
            var (sw, sh) = _vm.ScreenShape;
            var same = _vm.Deck is { } dk && Math.Abs(dk.Width / dk.Height - sw / sh) < 0.01;
            _sizeChip.Text = _vm.Deck is null ? "" : $"{AspectText(_vm.SlideW, _vm.SlideH)}{(same ? " · fits " + _vm.ScreenName : " · not the screen's shape")}";
            _sizeChip.Foreground = same ? Res("Text2") : Res("Warn");
        }
        if (_banner is not null && _bannerText is not null)
        {
            var text = _vm.Busy ?? _vm.FileReport;
            _banner.IsVisible = text is not null;
            _bannerText.Text = text;
            if (_bannerClose is not null) _bannerClose.IsVisible = _vm.Busy is null;
        }
        if (_show is not null) _show.IsEnabled = _vm.Slide is not null;
        if (_present is not null) _present.IsEnabled = _vm.Slide is not null;
        _railTimer.Stop();
        _railTimer.Start();
    }

    private static string AspectText(double w, double h)
    {
        var r = w / h;
        foreach (var (name, v) in new[] { ("16:9", 16 / 9.0), ("4:3", 4 / 3.0), ("1:1", 1.0), ("9:16", 9 / 16.0), ("21:9", 21 / 9.0), ("16:10", 1.6) })
            if (Math.Abs(r - v) < 0.01) return name;
        return $"{w:0} × {h:0}";
    }

    private bool FocusInInspector() =>
        _inspectorHost is not null && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Visual v && _inspectorHost.IsVisualAncestorOf(v);

    // ---------- Small builders ----------

    private static Button Btn(string text, string? icon = null, string classes = "small", string? tip = null)
    {
        var b = new Button { Classes = { } };
        foreach (var c in classes.Split(' ', StringSplitOptions.RemoveEmptyEntries)) b.Classes.Add(c);
        if (icon is null) b.Content = text;
        else
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new Icon { Kind = icon, Width = 13, Height = 13 } } };
            if (text.Length > 0) row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            b.Content = row;
        }
        if (tip is not null) ToolTip.SetTip(b, tip);
        return b;
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text, FontSize = 11, FontWeight = FontWeight.Bold, LetterSpacing = 1.1, Foreground = Res("Text3"), Margin = new Thickness(0, 6, 0, 0),
    };

    private static Control Row(params Control[] items)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",", items.Select((_, i) => i == 0 ? "Auto" : "*"))) };
        for (var i = 0; i < items.Length; i++)
        {
            Grid.SetColumn(items[i], i);
            if (i > 0) items[i].Margin = new Thickness(8, 0, 0, 0);
            g.Children.Add(items[i]);
        }
        return g;
    }

    private static TextBlock Field(string text) => new() { Text = text, FontSize = 12, Foreground = Res("Text2"), VerticalAlignment = VerticalAlignment.Center, MinWidth = 70 };

    private void Pick(string title, string[] patterns, Func<string, Task> use)
    {
        _ = Run();
        async Task Run()
        {
            if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } sp) return;
            var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title, AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType(title) { Patterns = patterns }],
            });
            if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
            try { await use(path); }
            catch (Exception ex) { AppServices.Instance.Live.RaiseToast("That file could not be added: " + ex.Message, true); }
        }
    }

    private static readonly string[] PicturePatterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.gif"];
}
