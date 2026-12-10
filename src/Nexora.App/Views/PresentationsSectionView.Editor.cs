using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Nexora.App.Controls;
using Nexora.App.Services;
using Nexora.App.ViewModels;
using Nexora.Core.Model;

namespace Nexora.App.Views;

public sealed partial class PresentationsSectionView
{
    private Control BuildEditor()
    {
        var vm = _vm!;
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), ColumnDefinitions = new ColumnDefinitions("230,*,330"), RowSpacing = 10 };

        // ---------- Top bar ----------
        _deckPick = new ComboBox { MinWidth = 220, MaxWidth = 320, PlaceholderText = "Open a presentation" };
        _deckPick.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Deck>((d, _) => new TextBlock { Text = d?.Title ?? "", TextTrimming = TextTrimming.CharacterEllipsis });
        _deckPick.SelectionChanged += (_, _) =>
        {
            if (_deckPick.SelectedItem is Deck d && d.Id != vm.Deck?.Id) vm.Open(d);
        };
        _title = new TextBox { MinWidth = 220, Watermark = "Presentation name", FontWeight = FontWeight.SemiBold };
        _title.LostFocus += (_, _) => vm.Rename(_title.Text ?? "");
        _title.KeyDown += (_, e) => { if (e.Key == Key.Enter) { vm.Rename(_title.Text ?? ""); Focus(); } };
        TrackTyping(_title);

        var newBtn = Btn("New", "plus", "small", "A new presentation");
        newBtn.Flyout = NewDeckFlyout();
        var more = Btn("", "list", "small ghost", "Duplicate or delete this presentation");
        var dup = new MenuItem { Header = "Duplicate this presentation" };
        dup.Click += async (_, _) => await vm.DuplicateDeckAsync();
        var del = new MenuItem { Header = "Delete this presentation…" };
        del.Click += (_, _) => ConfirmDelete();
        var fit = new MenuItem { Header = "Make the slides the main screen's shape" };
        fit.Click += (_, _) => vm.FitToScreen();
        var savePptx = new MenuItem { Header = "Save as PowerPoint (.pptx)…" };
        savePptx.Click += (_, _) => SaveAs("PowerPoint", "pptx", vm.ExportPptx);
        var savePdf = new MenuItem { Header = "Save as PDF…" };
        savePdf.Click += (_, _) => SaveAs("PDF", "pdf", vm.ExportPdf);
        more.Flyout = new MenuFlyout { Items = { dup, fit, new Separator(), savePptx, savePdf, new Separator(), del } };
        ToolTip.SetTip(more, "Duplicate, save as PowerPoint or PDF, or delete this presentation");

        var open = Btn("Open", "upload", "small", "Bring in a PowerPoint file");
        var openEditable = new MenuItem { Header = "PowerPoint, to edit here (.pptx)…" };
        openEditable.Click += (_, _) => Pick("PowerPoint", DeckFiles.ImportPatterns, path => vm.ImportAsync(path, asPictures: false));
        var openPictures = new MenuItem { Header = "A picture of each slide (PowerPoint, PDF, Keynote)…" };
        openPictures.Click += (_, _) => Pick("Slides", SlideImport.Extensions.Select(e => "*" + e).ToArray(), path => vm.ImportAsync(path, asPictures: true));
        open.Flyout = new MenuFlyout { Items = { openEditable, openPictures } };
        open.IsEnabled = vm.MayEdit;

        _undo = Btn("", "left", "small ghost", "Undo (Ctrl+Z)");
        _undo.Click += (_, _) => vm.Undo();
        _redo = Btn("", "right", "small ghost", "Redo (Ctrl+Y)");
        _redo.Click += (_, _) => vm.Redo();
        _saved = new TextBlock { FontSize = 12, Foreground = Res("Text3"), VerticalAlignment = VerticalAlignment.Center };

        _show = Btn("Show this slide", "send", "small", "Send the slide you are editing to the screens (Enter)");
        _show.Click += async (_, _) => await vm.ShowThisAsync();
        _present = Btn("Present", "play", "small primary", "Present from the first slide (F5). Shift+F5: from this slide.");
        var fromStart = new MenuItem { Header = "From the first slide (F5)" };
        fromStart.Click += (_, _) => vm.StartPresenting(true);
        var fromHere = new MenuItem { Header = "From this slide (Shift+F5)" };
        fromHere.Click += (_, _) => vm.StartPresenting(false);
        _present.Flyout = new MenuFlyout { Items = { fromStart, fromHere } };
        var take = Btn("Take down", "takedown", "small takedown", "Clear the presentation from the screens (Esc while presenting)");
        take.Click += async (_, _) => await vm.TakeDownAsync();

        var top = new DockPanel { LastChildFill = false };
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _deckPick, newBtn, open, more, _title, _undo, _redo, _saved } };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _show, _present, take } };
        DockPanel.SetDock(right, Dock.Right);
        top.Children.Add(right);
        top.Children.Add(left);
        var topCard = new Border { Classes = { "card" }, Padding = new Thickness(12, 8), Child = top };
        Grid.SetColumnSpan(topCard, 3);
        grid.Children.Add(topCard);

        // ---------- Insert bar ----------
        var insert = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 4 };
        void Add(string text, string icon, Action act, string tip)
        {
            var b = Btn(text, icon, "small ghost", tip);
            b.Click += (_, _) => act();
            insert.Children.Add(b);
        }
        Add("Text", "edit", () => vm.Insert(SlideObjectKind.Text), "A text box");
        var shapeBtn = Btn("Shape", "square", "small ghost", "Rectangles, circles, arrows and more");
        var shapes = new MenuFlyout();
        foreach (var k in Enum.GetValues<ShapeKind>())
        {
            var mi = new MenuItem { Header = k switch { ShapeKind.Rounded => "Rounded rectangle", _ => k.ToString() } };
            mi.Click += (_, _) => vm.Insert(SlideObjectKind.Shape, k);
            shapes.Items.Add(mi);
        }
        var lineItem = new MenuItem { Header = "Line" };
        lineItem.Click += (_, _) => vm.Insert(SlideObjectKind.Line);
        var arrowItem = new MenuItem { Header = "Line with an arrow" };
        arrowItem.Click += (_, _) => { vm.Insert(SlideObjectKind.Line); vm.EditSelected(o => o with { ArrowEnd = true }); };
        shapes.Items.Add(new Separator());
        shapes.Items.Add(lineItem);
        shapes.Items.Add(arrowItem);
        shapeBtn.Flyout = shapes;
        insert.Children.Add(shapeBtn);
        Add("Picture", "image", () => Pick("Pictures", PicturePatterns, async path =>
        {
            if (await vm.UploadPictureAsync(path) is { } name) vm.Insert(SlideObjectKind.Picture, file: name);
        }), "A picture from this PC (it is copied to every PC)");
        var videoBtn = Btn("Video", "film", "small ghost", "A video from the media bin, playing muted inside its box");
        videoBtn.Click += (_, _) =>
        {
            var menu = new MenuFlyout();
            var vids = vm.BinVideos;
            if (vids.Count == 0) menu.Items.Add(new MenuItem { Header = "No videos in the media bin yet (add them in Media & Playback)", IsEnabled = false });
            foreach (var v in vids.Take(40))
            {
                var mi = new MenuItem { Header = v.Title };
                mi.Click += (_, _) => vm.Insert(SlideObjectKind.Video, file: v.File);
                menu.Items.Add(mi);
            }
            menu.ShowAt(videoBtn);
        };
        insert.Children.Add(videoBtn);
        Add("Table", "grid", () => vm.Insert(SlideObjectKind.Table), "A table (the first row is the heading)");
        Add("QR code", "square", () => vm.Insert(SlideObjectKind.QrCode), "A QR code for a link (giving, connect card)");
        Add("Live verse", "scripture", () => vm.Insert(SlideObjectKind.Verse), "A Bible verse from the library, by its reference");
        Add("Clock", "countdown", () => vm.Insert(SlideObjectKind.Clock), "The time now, kept up to date on the screen");
        Add("Countdown", "minister", () => vm.Insert(SlideObjectKind.Countdown), "Minutes to a time of day");
        _sizeChip = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 4, 0) };
        var insertRow = new DockPanel { Children = { _sizeChip.Also(c => DockPanel.SetDock(c, Dock.Right)), insert } };
        var insertCard = new Border { Classes = { "card" }, Padding = new Thickness(8, 4), Child = insertRow };
        Grid.SetRow(insertCard, 1);
        Grid.SetColumn(insertCard, 1);
        grid.Children.Add(insertCard);

        // ---------- Slides rail ----------
        _rail = new StackPanel { Spacing = 6 };
        _railScroll = new ScrollViewer { Content = _rail, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var addSlide = Btn("Slide", "plus", "small", "A new slide after this one (Ctrl+M)");
        var templates = new MenuFlyout();
        foreach (var t in DeckTemplates.Names)
        {
            var mi = new MenuItem { Header = t };
            mi.Click += (_, _) => vm.AddSlide(t);
            templates.Items.Add(mi);
        }
        addSlide.Flyout = templates;
        var slideMore = Btn("", "list", "small ghost", "Duplicate, hide, move or delete this slide");
        var sDup = new MenuItem { Header = "Duplicate slide" };
        sDup.Click += (_, _) => vm.DuplicateSlide();
        var sHide = new MenuItem { Header = "Hide or show slide (skipped when presenting)" };
        sHide.Click += (_, _) => vm.ToggleHidden();
        var sUp = new MenuItem { Header = "Move up" };
        sUp.Click += (_, _) => vm.MoveSlide(vm.SlideIndex, vm.SlideIndex - 1);
        var sDown = new MenuItem { Header = "Move down" };
        sDown.Click += (_, _) => vm.MoveSlide(vm.SlideIndex, vm.SlideIndex + 1);
        var sDel = new MenuItem { Header = "Delete slide" };
        sDel.Click += (_, _) => vm.DeleteSlide();
        slideMore.Flyout = new MenuFlyout { Items = { sDup, sHide, sUp, sDown, new Separator(), sDel } };
        var railHead = new DockPanel { Margin = new Thickness(4, 0, 4, 8) };
        var railButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { addSlide, slideMore } };
        DockPanel.SetDock(railButtons, Dock.Right);
        railHead.Children.Add(railButtons);
        railHead.Children.Add(new TextBlock { Text = "Slides", Classes = { "h3" }, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold, FontSize = 15 });
        var railCard = new Border
        {
            Classes = { "card" }, Padding = new Thickness(8, 12, 8, 8),
            Child = new DockPanel { Children = { railHead.Also(h => DockPanel.SetDock(h, Dock.Top)), _railScroll } },
        };
        Grid.SetRow(railCard, 1);
        Grid.SetRowSpan(railCard, 2);
        grid.Children.Add(railCard);

        // ---------- Canvas and notes ----------
        _canvas = new SlideCanvas(vm);
        _notes = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 96,
            Watermark = "Speaker notes. They show in the presenter view and on the Stage Monitor.",
        };
        _notes.TextChanged += (_, _) =>
        {
            if (_loadingNotes || vm.Slide is null || _notes.Text == vm.Slide.Notes) return;
            vm.EditSlide(s => s with { Notes = _notes.Text ?? "" }, "notes");
        };
        TrackTyping(_notes);
        var centre = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 10 };
        centre.Children.Add(new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = _canvas, BorderBrush = Res("Line"), BorderThickness = new Thickness(1) });
        _bannerText = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        var closeBanner = Btn("", "x", "small ghost", "Close");
        closeBanner.Click += (_, _) => vm.ClearFileReport();
        DockPanel.SetDock(closeBanner, Dock.Right);
        _banner = new Border
        {
            IsVisible = false, Margin = new Thickness(12), Padding = new Thickness(12, 8), CornerRadius = new CornerRadius(8),
            Background = Res("Surface3"), BorderBrush = Res("Accent"), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Top,
            Child = new DockPanel { Children = { closeBanner, _bannerText } },
        };
        _bannerClose = closeBanner;
        centre.Children.Add(_banner);
        Grid.SetRow(_notes, 1);
        centre.Children.Add(_notes);
        Grid.SetRow(centre, 2);
        Grid.SetColumn(centre, 1);
        centre.Margin = new Thickness(10, 0);
        grid.Children.Add(centre);

        // ---------- Inspector ----------
        _inspectorHost = new Border { Classes = { "card" }, Padding = new Thickness(14, 12) };
        Grid.SetRow(_inspectorHost, 1);
        Grid.SetRowSpan(_inspectorHost, 2);
        Grid.SetColumn(_inspectorHost, 2);
        grid.Children.Add(_inspectorHost);

        if (!vm.MayEdit)
        {
            insertCard.IsEnabled = false;
            newBtn.IsEnabled = false;
        }
        return grid;
    }

    /// <summary>While the person types in a box, arrow keys and Delete stay in the box.</summary>
    private void TrackTyping(TextBox box)
    {
        box.GotFocus += (_, _) => { if (_vm is not null) _vm.TextFocused = true; };
        box.LostFocus += (_, _) => { if (_vm is not null) _vm.TextFocused = false; };
    }

    private Flyout NewDeckFlyout()
    {
        var name = new TextBox { Watermark = "Name, for example Grace That Holds · Week 3", Width = 300 };
        TrackTyping(name);
        var themes = new ComboBox { ItemsSource = DeckTheme.BuiltIn.Select(t => t.Name).ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var create = Btn("Create", null, "small primary");
        var flyout = new Flyout
        {
            Content = new StackPanel
            {
                Spacing = 8, Width = 300,
                Children =
                {
                    new TextBlock { Text = "New presentation", FontWeight = FontWeight.SemiBold, FontSize = 15 },
                    name, Field("Colours and fonts"), themes,
                    new TextBlock { Text = "The slides take the main screen's shape. You can change the look later.", FontSize = 12, Foreground = Res("Text3"), TextWrapping = TextWrapping.Wrap },
                    create,
                },
            },
        };
        create.Click += (_, _) =>
        {
            _vm?.NewDeck(name.Text ?? "", DeckTheme.BuiltIn[Math.Max(0, themes.SelectedIndex)].Theme);
            name.Text = "";
            flyout.Hide();
        };
        return flyout;
    }

    private void ConfirmDelete()
    {
        if (_vm?.Deck is not { } d || _deckPick is null) return;
        var yes = Btn("Delete for every PC", "trash", "small warn");
        var flyout = new Flyout
        {
            Content = new StackPanel
            {
                Spacing = 8, Width = 280,
                Children =
                {
                    new TextBlock { Text = $"Delete “{d.Title}”?", FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = "It goes from every PC. This cannot be undone.", FontSize = 12, Foreground = Res("Text3"), TextWrapping = TextWrapping.Wrap },
                    yes,
                },
            },
        };
        yes.Click += async (_, _) => { flyout.Hide(); await _vm.DeleteDeckAsync(); };
        flyout.ShowAt(_deckPick);
    }

    // ---------- Slides rail ----------

    private void BuildRail()
    {
        if (_vm is null || _rail is null) return;
        _rail.Children.Clear();
        if (_vm.Deck is not { } deck)
        {
            _rail.Children.Add(new TextBlock
            {
                Text = "No presentation yet. Press New to make one.", TextWrapping = TextWrapping.Wrap, Foreground = Res("Text3"), FontSize = 12, Margin = new Thickness(6),
            });
            return;
        }
        var sections = deck.SectionsOfSlides();
        var seen = new HashSet<string>();
        for (var i = 0; i < deck.Slides.Count; i++)
        {
            var slide = deck.Slides[i];
            if (slide.Section.Trim().Length > 0 || i == 0 && sections[0].Length > 0)
                _rail.Children.Add(new TextBlock
                {
                    Text = sections[i].ToUpperInvariant(), FontSize = 11, FontWeight = FontWeight.Bold, LetterSpacing = 1.1, Foreground = Res("Accent"),
                    Margin = new Thickness(4, i == 0 ? 0 : 8, 0, 0),
                });
            seen.Add(slide.Id);
            if (!_thumbs.TryGetValue(slide.Id, out var cached) || !ReferenceEquals(cached.Slide, slide) || cached.Thumb.Tag as string != Signature(deck))
            {
                var thumb = new Viewbox { Stretch = Stretch.Uniform, Child = DeckRenderer.Build(slide, deck.Look, deck.Width, deck.Height, live: false), Tag = Signature(deck) };
                cached = (slide, thumb);
                _thumbs[slide.Id] = cached;
            }
            if (cached.Thumb.Parent is Panel old) old.Children.Remove(cached.Thumb);
            if (cached.Thumb.Parent is Decorator dec) dec.Child = null;
            var index = i;
            var current = i == _vm.SlideIndex;
            var live = i == _vm.LiveIndex && _vm.Showing;
            var frame = new Border
            {
                CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = cached.Thumb,
                BorderThickness = new Thickness(current || live ? 2.5 : 1),
                BorderBrush = live ? Res("Live") : current ? Res("Accent") : Res("Line"),
                Opacity = slide.Hidden ? 0.45 : 1,
            };
            var label = new DockPanel { Margin = new Thickness(2, 3, 2, 0) };
            var tags = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            if (live) tags.Children.Add(Tag("LIVE", "Live"));
            if (slide.Hidden) tags.Children.Add(Tag("HIDDEN", "Text3"));
            if (slide.Transition?.Kind == SlideTransitionKind.Morph) tags.Children.Add(Tag("MORPH", "PreviewBrush"));
            if (SlideMotion.Steps(slide) is var clicks and > 0) tags.Children.Add(Tag($"{clicks} CLICK{(clicks == 1 ? "" : "S")}", "PreviewBrush"));
            else if (slide.Builds is { Count: > 0 }) tags.Children.Add(Tag("ANIMATED", "PreviewBrush"));
            DockPanel.SetDock(tags, Dock.Right);
            label.Children.Add(tags);
            label.Children.Add(new TextBlock { Text = $"{i + 1}", FontSize = 11, Foreground = current ? Res("Text1") : Res("Text3") });
            var item = new Button
            {
                Padding = new Thickness(4), Background = Brushes.Transparent, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = new StackPanel { Children = { frame, label } },
            };
            ToolTip.SetTip(item, slide.Title);
            item.Click += (_, _) => _vm.GoTo(index);
            item.DoubleTapped += async (_, _) => await _vm.SendSlideAsync(index);
            DragSlides(item, index);
            _rail.Children.Add(item);
        }
        foreach (var gone in _thumbs.Keys.Where(k => !seen.Contains(k)).ToList()) _thumbs.Remove(gone);
    }

    private static string Signature(Deck d) => $"{d.Width}x{d.Height}/{d.Look.GetHashCode()}";

    private Border? _banner;
    private TextBlock? _bannerText;
    private Button? _bannerClose;

    private void SaveAs(string what, string ext, Action<string> save)
    {
        _ = Run();
        async Task Run()
        {
            if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } sp || _vm?.Deck is not { } d) return;
            var file = await sp.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
            {
                Title = "Save as " + what, SuggestedFileName = SlideImport.SafeName(d.Title) + "." + ext, DefaultExtension = ext,
                FileTypeChoices = [new Avalonia.Platform.Storage.FilePickerFileType(what) { Patterns = ["*." + ext] }],
            });
            if (file?.TryGetLocalPath() is { } path) save(path);
        }
    }

    private static Control Tag(string text, string brush) => new Border
    {
        CornerRadius = new CornerRadius(3), Padding = new Thickness(4, 0), Background = Res(brush),
        Child = new TextBlock { Text = text, FontSize = 9.5, FontWeight = FontWeight.Bold, Foreground = Brushes.Black },
    };

    /// <summary>Drag a slide up or down the list to move it.</summary>
    private void DragSlides(Button item, int index)
    {
        Point? down = null;
        item.AddHandler(PointerPressedEvent, (_, e) => down = e.GetPosition(_rail), Avalonia.Interactivity.RoutingStrategies.Tunnel);
        item.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (down is not { } d || _vm is null || _rail is null) return;
            var p = e.GetPosition(_rail);
            down = null;
            if (Math.Abs(p.Y - d.Y) < 24) return;
            // Which slide is under the pointer now?
            var buttons = _rail.Children.OfType<Button>().ToList();
            var target = buttons.FindIndex(b => b.Bounds.Top <= p.Y && b.Bounds.Bottom >= p.Y);
            if (target < 0) target = p.Y < 0 ? 0 : buttons.Count - 1;
            if (target != index) _vm.MoveSlide(index, target);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }
}
