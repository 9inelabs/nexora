using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Nexora.App.Controls;
using Nexora.App.ViewModels;
using Nexora.Core.Model;

namespace Nexora.App.Views;

public sealed partial class PresentationsSectionView
{
    private static readonly string[] TabNames = ["Design", "Slide", "Arrange"];

    /// <summary>Builds the inspector again. Without <paramref name="force"/>, only when the selection or the slide changed.</summary>
    private void BuildInspector(bool force)
    {
        if (_vm is null || _inspectorHost is null) return;
        var key = $"{_vm.Deck?.Id}/{_vm.SlideIndex}/{string.Join(",", _vm.Selected)}/{_tab}";
        if (!force && key == _inspectorKey) return;
        if (force && FocusInInspector()) return;
        _inspectorKey = key;

        var stack = new StackPanel { Spacing = 8 };
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 0, 0, 6) };
        for (var i = 0; i < TabNames.Length; i++)
        {
            var n = i;
            var b = new Button { Content = TabNames[i], Classes = { "tab" } };
            if (i == _tab) b.Classes.Add("selected");
            b.Click += (_, _) => { _tab = n; BuildInspector(true); };
            tabs.Children.Add(b);
        }
        stack.Children.Add(tabs);

        if (_vm.Deck is null)
            stack.Children.Add(new TextBlock { Text = "Make or open a presentation to start.", Foreground = Res("Text3"), TextWrapping = TextWrapping.Wrap });
        else
            switch (_tab)
            {
                case 0: DesignTab(stack); break;
                case 1: SlideTab(stack); break;
                default: ArrangeTab(stack); break;
            }
        stack.IsEnabled = _vm.MayEdit;
        _inspectorHost.Child = new ScrollViewer { Content = new Border { Padding = new Thickness(0, 0, 14, 0), Child = stack }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    // ---------- Design: the selected object ----------

    private void DesignTab(StackPanel s)
    {
        var vm = _vm!;
        var sel = vm.SelectedObjects;
        if (sel.Count == 0)
        {
            s.Children.Add(new TextBlock
            {
                Text = "Click something on the slide to style it, or add text, shapes and pictures from the bar above the slide.",
                Foreground = Res("Text3"), TextWrapping = TextWrapping.Wrap, FontSize = 12.5,
            });
            return;
        }
        var o = sel[0];
        s.Children.Add(new TextBlock { Text = sel.Count == 1 ? $"{KindName(o.Kind)} · {o.Name}" : $"{sel.Count} objects", FontWeight = FontWeight.SemiBold, FontSize = 14 });

        if (sel.Count == 1)
        {
            var name = new TextBox { Text = o.Name, Watermark = "Name (objects with the same name glide in Morph)" };
            TrackTyping(name);
            name.LostFocus += (_, _) => vm.EditSelected(x => x with { Name = (name.Text ?? "").Trim() });
            s.Children.Add(Row(Field("Name"), name));
            KindControls(s, o);
        }

        var wordsAll = sel.All(x => x.HasWords || x.Kind is SlideObjectKind.Clock or SlideObjectKind.Countdown or SlideObjectKind.Table);
        if (wordsAll) TextControls(s, o);

        if (sel.All(x => x.Kind is SlideObjectKind.Shape or SlideObjectKind.Line or SlideObjectKind.Picture or SlideObjectKind.Video or SlideObjectKind.Table or SlideObjectKind.QrCode))
            ShapeControls(s, o);

        s.Children.Add(Label("PLACE"));
        if (sel.Count == 1)
        {
            s.Children.Add(Row(Field("Left, top"), Num(o.X * vm.SlideW, v => vm.EditSelected(x => x with { X = v / vm.SlideW }, "x")), Num(o.Y * vm.SlideH, v => vm.EditSelected(x => x with { Y = v / vm.SlideH }, "y"))));
            s.Children.Add(Row(Field("Width, height"), Num(o.W * vm.SlideW, v => vm.EditSelected(x => x with { W = Math.Max(SlideObject.MinSize, v / vm.SlideW) }, "w")),
                Num(o.H * vm.SlideH, v => vm.EditSelected(x => x with { H = Math.Max(o.Kind == SlideObjectKind.Line ? 0 : SlideObject.MinSize, v / vm.SlideH) }, "h"))));
        }
        s.Children.Add(Row(Field("Turn"), Slide(o.Rotation, -180, 180, v => vm.EditSelected(x => x with { Rotation = Math.Round(v) }, "rot"), "0°")));
        s.Children.Add(Row(Field("See-through"), Slide(o.Opacity * 100, 0, 100, v => vm.EditSelected(x => x with { Opacity = v / 100 }, "op"), "0'%'")));
    }

    private static string KindName(SlideObjectKind k) => k switch
    {
        SlideObjectKind.QrCode => "QR code",
        SlideObjectKind.Verse => "Live verse",
        _ => k.ToString(),
    };

    private void KindControls(StackPanel s, SlideObject o)
    {
        var vm = _vm!;
        switch (o.Kind)
        {
            case SlideObjectKind.Text or SlideObjectKind.Shape:
            {
                var text = new TextBox { Text = o.Text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 70, Watermark = o.Kind == SlideObjectKind.Shape ? "Words on the shape (optional)" : "Words" };
                TrackTyping(text);
                text.TextChanged += (_, _) => { if (text.IsFocused) vm.EditSelected(x => x with { Text = text.Text ?? "" }, "text"); };
                s.Children.Add(text);
                break;
            }
            case SlideObjectKind.Verse:
            {
                var reference = new TextBox { Text = o.Data, Watermark = "John 3:16-17, or John 3:16 NKJV" };
                TrackTyping(reference);
                var found = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = o.Text.Length > 0 ? Res("Text3") : Res("Warn"),
                    Text = o.Text.Length > 0 ? "Words from the Bible library on this PC." : "Not found. Check the reference, or add the translation in Settings." };
                reference.LostFocus += (_, _) => vm.SetVerse(reference.Text ?? "");
                reference.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) vm.SetVerse(reference.Text ?? ""); };
                s.Children.Add(Row(Field("Reference"), reference));
                s.Children.Add(found);
                break;
            }
            case SlideObjectKind.QrCode:
            {
                var link = new TextBox { Text = o.Data, Watermark = "https://…" };
                TrackTyping(link);
                link.LostFocus += (_, _) => vm.EditSelected(x => x with { Data = (link.Text ?? "").Trim() });
                s.Children.Add(Row(Field("Link"), link));
                break;
            }
            case SlideObjectKind.Countdown:
            {
                var at = new TextBox { Text = o.Data, Watermark = "10:30" };
                TrackTyping(at);
                at.LostFocus += (_, _) => vm.EditSelected(x => x with { Data = (at.Text ?? "").Trim() });
                s.Children.Add(Row(Field("Counts to"), at));
                break;
            }
            case SlideObjectKind.Table:
            {
                var rows = string.Join("\n", (o.Rows ?? []).Select(r => string.Join(" | ", r)));
                var box = new TextBox { Text = rows, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, MinHeight = 90, FontFamily = OverlayRenderer.Mono, FontSize = 12 };
                TrackTyping(box);
                box.LostFocus += (_, _) => vm.EditSelected(x => x with
                {
                    Rows = (box.Text ?? "").Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0)
                        .Select(l => (IReadOnlyList<string>)l.Split('|').Select(c => c.Trim()).ToList()).ToList(),
                });
                s.Children.Add(Field("One row a line, cells split with |. The first row is the heading."));
                s.Children.Add(box);
                break;
            }
            case SlideObjectKind.Picture:
            {
                var change = Btn("Change picture…", "image");
                change.Click += (_, _) => Pick("Pictures", PicturePatterns, async path =>
                {
                    if (await vm.UploadPictureAsync(path) is { } file) vm.EditSelected(x => x with { File = file });
                });
                s.Children.Add(change);
                s.Children.Add(Row(Field("Fit"), Choice(["Fill the box", "Whole picture", "Stretch"], (int)o.Fit, i => vm.EditSelected(x => x with { Fit = (PictureFit)i }))));
                break;
            }
            case SlideObjectKind.Video:
            {
                var vids = vm.BinVideos;
                var pick = new ComboBox { ItemsSource = vids.Select(v => v.Title).ToList(), SelectedIndex = vids.ToList().FindIndex(v => v.File == o.File), HorizontalAlignment = HorizontalAlignment.Stretch };
                pick.SelectionChanged += (_, _) => { if (pick.SelectedIndex >= 0) vm.EditSelected(x => x with { File = vids[pick.SelectedIndex].File }); };
                s.Children.Add(Row(Field("Video"), pick));
                s.Children.Add(Row(Field("Fit"), Choice(["Fill the box", "Whole picture", "Stretch"], (int)o.Fit, i => vm.EditSelected(x => x with { Fit = (PictureFit)i }))));
                s.Children.Add(new TextBlock { Text = "Plays muted, over and over, on the screens. The editor shows its still.", FontSize = 12, Foreground = Res("Text3"), TextWrapping = TextWrapping.Wrap });
                break;
            }
        }
    }

    private void TextControls(StackPanel s, SlideObject o)
    {
        var vm = _vm!;
        s.Children.Add(Label("WORDS"));
        var fonts = Fonts();
        var font = new ComboBox { ItemsSource = fonts, SelectedItem = fonts.Contains(o.Font) ? o.Font : null, PlaceholderText = o.Font, HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 320 };
        font.SelectionChanged += (_, _) => { if (font.SelectedItem is string f && f != o.Font) vm.EditSelected(x => x with { Font = f }); };
        s.Children.Add(Row(Field("Font"), font));
        s.Children.Add(Row(Field("Size"), Num(o.FontSize, v => vm.EditSelected(x => x with { FontSize = v }, "size")),
            Toggle("B", o.Bold, v => vm.EditSelected(x => x with { Bold = v }), "Bold"),
            Toggle("I", o.Italic, v => vm.EditSelected(x => x with { Italic = v }), "Italic"),
            Toggle("U", o.Underline, v => vm.EditSelected(x => x with { Underline = v }), "Underline"),
            Toggle("Aa", o.Caps, v => vm.EditSelected(x => x with { Caps = v }), "Capitals")));
        s.Children.Add(Row(Field("Colour"), Swatches(o.Colour, c => vm.EditSelected(x => x with { Colour = c }))));
        string[] aligns = ["left", "center", "right", "justify"];
        s.Children.Add(Row(Field("Across"), Choice(["Left", "Centre", "Right", "Justify"], Math.Max(0, Array.IndexOf(aligns, o.Align)), i => vm.EditSelected(x => x with { Align = aligns[i] }))));
        string[] valigns = ["top", "middle", "bottom"];
        s.Children.Add(Row(Field("Down"), Choice(["Top", "Middle", "Bottom"], Math.Max(0, Array.IndexOf(valigns, o.VAlign)), i => vm.EditSelected(x => x with { VAlign = valigns[i] }))));
        s.Children.Add(Row(Field("Line height"), Slide(o.LineHeight * 100, 80, 220, v => vm.EditSelected(x => x with { LineHeight = v / 100 }, "lh"), "0'%'")));
        s.Children.Add(Row(Field("Spacing"), Slide(o.LetterSpacing, -4, 30, v => vm.EditSelected(x => x with { LetterSpacing = Math.Round(v) }, "ls"), "0")));
        var fit = new CheckBox { Content = "Shrink words to fit the box", IsChecked = o.AutoFit };
        fit.IsCheckedChanged += (_, _) => vm.EditSelected(x => x with { AutoFit = fit.IsChecked == true });
        s.Children.Add(fit);
    }

    private void ShapeControls(StackPanel s, SlideObject o)
    {
        var vm = _vm!;
        s.Children.Add(Label(o.Kind == SlideObjectKind.Line ? "LINE" : "FILL AND OUTLINE"));
        if (o.Kind == SlideObjectKind.Shape)
            s.Children.Add(Row(Field("Shape"), Choice(Enum.GetNames<ShapeKind>(), (int)o.Shape, i => vm.EditSelected(x => x with { Shape = (ShapeKind)i }))));
        if (o.Kind is SlideObjectKind.Shape or SlideObjectKind.Table or SlideObjectKind.QrCode)
            s.Children.Add(Row(Field(o.Kind == SlideObjectKind.Table ? "Heading" : "Fill"), Swatches(o.Fill, c => vm.EditSelected(x => x with { Fill = c }), allowNone: o.Kind == SlideObjectKind.Shape)));
        s.Children.Add(Row(Field(o.Kind == SlideObjectKind.Line ? "Colour" : "Outline"), Swatches(o.Stroke, c => vm.EditSelected(x => x with { Stroke = c, StrokeWidth = x.StrokeWidth <= 0 && c is not null ? 4 : x.StrokeWidth }), allowNone: o.Kind != SlideObjectKind.Line)));
        s.Children.Add(Row(Field("Thickness"), Slide(o.StrokeWidth, 0, 40, v => vm.EditSelected(x => x with { StrokeWidth = Math.Round(v) }, "sw"), "0")));
        if (o.Kind == SlideObjectKind.Line)
        {
            var arrow = new CheckBox { Content = "Arrow at the end", IsChecked = o.ArrowEnd };
            arrow.IsCheckedChanged += (_, _) => vm.EditSelected(x => x with { ArrowEnd = arrow.IsChecked == true });
            s.Children.Add(arrow);
        }
        else s.Children.Add(Row(Field("Corners"), Slide(o.Corner, 0, 200, v => vm.EditSelected(x => x with { Corner = Math.Round(v) }, "corner"), "0")));
    }

    // ---------- Slide ----------

    private void SlideTab(StackPanel s)
    {
        var vm = _vm!;
        if (vm.Slide is not { } slide) return;
        s.Children.Add(new TextBlock { Text = $"Slide {vm.SlideIndex + 1} of {vm.Deck!.Slides.Count}", FontWeight = FontWeight.SemiBold, FontSize = 14 });
        var section = new TextBox { Text = slide.Section, Watermark = "Starts a section, for example Sermon" };
        TrackTyping(section);
        section.LostFocus += (_, _) => vm.EditSlide(x => x with { Section = (section.Text ?? "").Trim() });
        s.Children.Add(Row(Field("Section"), section));
        var hidden = new CheckBox { Content = "Hide this slide when presenting", IsChecked = slide.Hidden };
        hidden.IsCheckedChanged += (_, _) => vm.EditSlide(x => x with { Hidden = hidden.IsChecked == true });
        s.Children.Add(hidden);
        s.Children.Add(Label("BACKGROUND"));
        s.Children.Add(Swatches(slide.Background ?? vm.Theme.Background, c => vm.EditSlide(x => x with { Background = c == vm.Theme.Background ? null : c })));
        var pic = Btn(slide.BackgroundFile is null ? "Picture behind the slide…" : "Change the picture…", "image");
        pic.Click += (_, _) => Pick("Pictures", PicturePatterns, async path =>
        {
            if (await vm.UploadPictureAsync(path) is { } file) vm.EditSlide(x => x with { BackgroundFile = file });
        });
        var clearPic = Btn("Remove", "x", "small ghost");
        clearPic.IsVisible = slide.BackgroundFile is not null;
        clearPic.Click += (_, _) => vm.EditSlide(x => x with { BackgroundFile = null });
        s.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { pic, clearPic } });

        s.Children.Add(Label("WHOLE PRESENTATION"));
        var theme = new ComboBox { ItemsSource = DeckTheme.BuiltIn.Select(t => t.Name).ToList(), PlaceholderText = "Change colours and fonts…", HorizontalAlignment = HorizontalAlignment.Stretch };
        theme.SelectionChanged += (_, _) => { if (theme.SelectedIndex >= 0) vm.UseTheme(DeckTheme.BuiltIn[theme.SelectedIndex].Theme, recolour: true); };
        s.Children.Add(Row(Field("Look"), theme));
        s.Children.Add(Row(Field("Accent"), Swatches(vm.Theme.Accent, c => vm.UseTheme(vm.Theme with { Accent = c ?? vm.Theme.Accent }, recolour: true))));
        var size = Btn("Use the main screen's shape", "monitor");
        size.Click += (_, _) => vm.FitToScreen();
        s.Children.Add(size);
        s.Children.Add(new TextBlock
        {
            Text = $"Slides are {vm.SlideW:0} × {vm.SlideH:0}. {vm.ScreenName} is {vm.ScreenShape.W:0} × {vm.ScreenShape.H:0}; a slide of another shape shows whole, with its background round it.",
            FontSize = 12, Foreground = Res("Text3"), TextWrapping = TextWrapping.Wrap,
        });
    }

    // ---------- Arrange ----------

    private void ArrangeTab(StackPanel s)
    {
        var vm = _vm!;
        var sel = vm.SelectedObjects;
        s.Children.Add(Label("ORDER"));
        s.Children.Add(Wrap(
            Act("To front", () => vm.Arrange(PresentationsSectionViewModel.Order.Front), sel.Count > 0),
            Act("Forward", () => vm.Arrange(PresentationsSectionViewModel.Order.Forward), sel.Count > 0),
            Act("Backward", () => vm.Arrange(PresentationsSectionViewModel.Order.Backward), sel.Count > 0),
            Act("To back", () => vm.Arrange(PresentationsSectionViewModel.Order.Back), sel.Count > 0)));
        s.Children.Add(Label(sel.Count > 1 ? "LINE UP WITH EACH OTHER" : "LINE UP WITH THE SLIDE"));
        s.Children.Add(Wrap(
            Act("Left", () => vm.Align(SlideSnap.AlignTo.Left), sel.Count > 0),
            Act("Centre", () => vm.Align(SlideSnap.AlignTo.Centre), sel.Count > 0),
            Act("Right", () => vm.Align(SlideSnap.AlignTo.Right), sel.Count > 0),
            Act("Top", () => vm.Align(SlideSnap.AlignTo.Top), sel.Count > 0),
            Act("Middle", () => vm.Align(SlideSnap.AlignTo.Middle), sel.Count > 0),
            Act("Bottom", () => vm.Align(SlideSnap.AlignTo.Bottom), sel.Count > 0)));
        s.Children.Add(Wrap(
            Act("Even gaps across", () => vm.Distribute(true), sel.Count > 2),
            Act("Even gaps down", () => vm.Distribute(false), sel.Count > 2)));
        s.Children.Add(Label("GROUP, LOCK, HIDE"));
        s.Children.Add(Wrap(
            Act("Group", vm.Group, sel.Count > 1),
            Act("Ungroup", vm.Ungroup, sel.Any(o => o.Group is not null)),
            Act(sel.Count > 0 && sel.All(o => o.Locked) ? "Unlock" : "Lock", () => { var l = !sel.All(o => o.Locked); vm.EditSelected(o => o with { Locked = l }); }, sel.Count > 0),
            Act("Duplicate", vm.Duplicate, sel.Count > 0),
            Act("Delete", vm.DeleteSelected, sel.Count > 0)));

        s.Children.Add(Label("LAYERS · TOP FIRST"));
        if (vm.Slide is not { } slide) return;
        foreach (var o in slide.Objects.Reverse())
        {
            var picked = vm.Selected.Contains(o.Id);
            var eye = Btn("", "eye", "small ghost", o.Hidden ? "Show" : "Hide");
            eye.Opacity = o.Hidden ? 0.4 : 1;
            eye.Click += (_, _) => { vm.Select(o.Id); vm.EditSelected(x => x with { Hidden = !x.Hidden }); };
            var lockBtn = Btn("", "lock", "small ghost", o.Locked ? "Unlock" : "Lock");
            lockBtn.Opacity = o.Locked ? 1 : 0.35;
            lockBtn.Click += (_, _) => { vm.Select(o.Id); vm.EditSelected(x => x with { Locked = !x.Locked }); };
            var name = new Button
            {
                Background = picked ? Res("TintAccent") : Brushes.Transparent, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 4),
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = o.Name, FontWeight = FontWeight.SemiBold, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = KindName(o.Kind) + " · " + o.Describe, FontSize = 11, Foreground = Res("Text3"), TextTrimming = TextTrimming.CharacterEllipsis },
                    },
                },
            };
            name.Click += (_, _) => vm.Select(o.Id);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
            row.Children.Add(name);
            Grid.SetColumn(eye, 1);
            Grid.SetColumn(lockBtn, 2);
            row.Children.Add(eye);
            row.Children.Add(lockBtn);
            s.Children.Add(row);
        }
    }

    // ---------- Controls ----------

    private static WrapPanel Wrap(params Control[] items)
    {
        var w = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
        foreach (var i in items) w.Children.Add(i);
        return w;
    }

    private static Button Act(string text, Action act, bool enabled)
    {
        var b = Btn(text);
        b.IsEnabled = enabled;
        b.Click += (_, _) => act();
        return b;
    }

    private Control Num(double value, Action<double> set)
    {
        var box = new TextBox { Text = value.ToString("0", CultureInfo.InvariantCulture), MinWidth = 60, HorizontalContentAlignment = HorizontalAlignment.Right };
        TrackTyping(box);
        void Commit()
        {
            if (double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && Math.Abs(v - value) > 0.01) set(v);
        }
        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) Commit();
            if (e.Key is Avalonia.Input.Key.Up or Avalonia.Input.Key.Down && double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
            {
                n += (e.Key == Avalonia.Input.Key.Up ? 1 : -1) * (e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Shift) ? 10 : 1);
                box.Text = n.ToString("0", CultureInfo.InvariantCulture);
                set(n);
                value = n;
                e.Handled = true;
            }
        };
        return box;
    }

    private static Control Slide(double value, double min, double max, Action<double> set, string format)
    {
        var slider = new Slider { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), Margin = new Thickness(0, -8, 0, -6) };
        var shown = new TextBlock { Text = slider.Value.ToString(format, CultureInfo.InvariantCulture), FontSize = 12, Foreground = Res("Text3"), MinWidth = 40, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
        slider.ValueChanged += (_, e) =>
        {
            shown.Text = e.NewValue.ToString(format, CultureInfo.InvariantCulture);
            set(e.NewValue);
        };
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        g.Children.Add(slider);
        Grid.SetColumn(shown, 1);
        g.Children.Add(shown);
        return g;
    }

    private static Control Choice(IReadOnlyList<string> names, int selected, Action<int> set)
    {
        var box = new ComboBox { ItemsSource = names, SelectedIndex = selected, HorizontalAlignment = HorizontalAlignment.Stretch };
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0 && box.SelectedIndex != selected) set(box.SelectedIndex); };
        return box;
    }

    private Control Toggle(string text, bool on, Action<bool> set, string tip)
    {
        var t = new ToggleButton { Content = text, IsChecked = on, Padding = new Thickness(8, 4), MinWidth = 30, FontWeight = text == "B" ? FontWeight.Bold : FontWeight.Normal, FontStyle = text == "I" ? FontStyle.Italic : FontStyle.Normal };
        ToolTip.SetTip(t, tip);
        t.IsCheckedChanged += (_, _) => set(t.IsChecked == true);
        return t;
    }

    /// <summary>The deck's colours and a few more, and a box for any colour ("#4A90D9").</summary>
    private Control Swatches(string? current, Action<string?> set, bool allowNone = false)
    {
        var wrap = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
        if (allowNone)
        {
            var none = new Button
            {
                Width = 22, Height = 22, Padding = new Thickness(0), CornerRadius = new CornerRadius(5), Background = Res("Surface2"),
                BorderBrush = current is null ? Res("Accent") : Res("Line"), BorderThickness = new Thickness(current is null ? 2 : 1),
                Content = new Icon { Kind = "x", Width = 11, Height = 11 },
            };
            ToolTip.SetTip(none, "None");
            none.Click += (_, _) => set(null);
            wrap.Children.Add(none);
        }
        foreach (var c in _vm!.Theme.AllSwatches)
        {
            var same = string.Equals(c, current, StringComparison.OrdinalIgnoreCase);
            var b = new Button
            {
                Width = 22, Height = 22, Padding = new Thickness(0), CornerRadius = new CornerRadius(5), Background = DeckRenderer.Brush(c),
                BorderBrush = same ? Res("Accent") : Res("Line"), BorderThickness = new Thickness(same ? 2 : 1),
            };
            ToolTip.SetTip(b, c);
            b.Click += (_, _) => set(c);
            wrap.Children.Add(b);
        }
        var hex = new TextBox { Text = current ?? "", Watermark = "#RRGGBB", Width = 86, FontSize = 12 };
        TrackTyping(hex);
        void Commit()
        {
            var t = (hex.Text ?? "").Trim();
            if (t.Length > 0 && !t.StartsWith('#')) t = "#" + t;
            if (Color.TryParse(t, out _) && !string.Equals(t, current, StringComparison.OrdinalIgnoreCase)) set(t.ToUpperInvariant());
        }
        hex.LostFocus += (_, _) => Commit();
        hex.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Commit(); };
        wrap.Children.Add(hex);
        return wrap;
    }

    private static List<string>? _fonts;

    private static List<string> Fonts()
    {
        if (_fonts is not null) return _fonts;
        var list = new List<string>(ScriptureRenderer.BundledFonts);
        try { list.AddRange(FontManager.Current.SystemFonts.Select(f => f.Name).Where(n => !list.Contains(n)).OrderBy(n => n)); }
        catch (Exception) { }
        return _fonts = list;
    }
}
