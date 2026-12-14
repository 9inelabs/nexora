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
    private static readonly string[] TabNames = ["Design", "Slide", "Animate", "Arrange"];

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
                case 2: AnimateTab(stack); break;
                default: ArrangeTab(stack); break;
            }
        if (_canvas is not null && _canvas.ShowMotion != (_tab == 2))
        {
            _canvas.ShowMotion = _tab == 2;
            _canvas.Refresh();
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

    // ---------- Animate ----------

    private static readonly (SlideTransitionKind Kind, string Name, string Icon)[] Transitions =
    [
        (SlideTransitionKind.Cut, "Cut", "x"), (SlideTransitionKind.Fade, "Fade", "eye"), (SlideTransitionKind.Push, "Push", "right"),
        (SlideTransitionKind.Wipe, "Wipe", "square"), (SlideTransitionKind.Zoom, "Zoom", "plus"), (SlideTransitionKind.Morph, "Morph", "slides"),
    ];

    private void AnimateTab(StackPanel s)
    {
        var vm = _vm!;
        if (vm.Slide is not { } slide) return;
        var t = slide.Arrival;

        s.Children.Add(Label("HOW THIS SLIDE COMES IN"));
        var grid = new UniformGrid { Columns = 3 };
        foreach (var (kind, name, icon) in Transitions)
        {
            var on = t.Kind == kind;
            var b = new Button
            {
                Margin = new Thickness(2), Padding = new Thickness(4, 8), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
                Background = on ? Res("TintAccent") : Res("Surface2"), BorderBrush = on ? Res("Accent") : Res("Line"), BorderThickness = new Thickness(on ? 1.5 : 1),
                Content = new StackPanel
                {
                    Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        new Icon { Kind = icon, Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center },
                        new TextBlock { Text = name, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Foreground = on ? Res("Accent") : Res("Text1") },
                    },
                },
            };
            b.Click += (_, _) => vm.SetTransition(t with { Kind = kind, Ms = kind == SlideTransitionKind.Morph && t.Ms < 800 ? 1000 : t.Ms });
            grid.Children.Add(b);
        }
        s.Children.Add(grid);
        if (t.Kind != SlideTransitionKind.Cut)
            s.Children.Add(Row(Field("Length"), Slide(t.Ms / 1000.0, 0.1, 5, v => vm.SetTransition(t with { Ms = (int)Math.Round(v * 1000) }, "transition-ms"), "0.0 s")));
        if (t.Kind is SlideTransitionKind.Push or SlideTransitionKind.Wipe)
            s.Children.Add(Row(Field("From"), Choice(["The left", "The right", "The top", "The bottom"], (int)t.Direction, i => vm.SetTransition(t with { Direction = (MotionDirection)i }))));
        if (t.Kind == SlideTransitionKind.Morph)
        {
            var before = vm.SlideIndex > 0 ? vm.Deck!.Slides[vm.SlideIndex - 1] : null;
            var pairs = before is null ? 0 : SlideMotion.Matches(before, slide).Count;
            s.Children.Add(new TextBlock
            {
                Text = before is null
                    ? "Morph glides from the slide before. This is the first slide, so it will fade."
                    : $"{pairs} object{(pairs == 1 ? "" : "s")} glide from slide {vm.SlideIndex}: objects with the same name on both slides move, resize, turn and change colour. The rest fade. Tip: duplicate a slide, move things, then pick Morph.",
                FontSize = 12, Foreground = Res("Text3"), TextWrapping = TextWrapping.Wrap,
            });
        }
        var all = Btn("Use on every slide", "check");
        all.Click += (_, _) => vm.TransitionForAll();
        var play = Btn("Preview", "play", "small primary", "Play this slide here, as the screens will");
        play.Click += (_, _) => vm.Preview();
        s.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { play, all } });

        s.Children.Add(Label("ANIMATE THE SELECTED OBJECT"));
        var sel = vm.SelectedObjects;
        if (sel.Count == 0)
            s.Children.Add(new TextBlock { Text = "Pick something on the slide to animate it.", FontSize = 12, Foreground = Res("Text3"), TextWrapping = TextWrapping.Wrap });
        var adds = new UniformGrid { Columns = 2 };
        foreach (var (type, name, icon) in new[] { (BuildType.Entrance, "Comes in", "plus"), (BuildType.Emphasis, "Stands out", "bolt"), (BuildType.Exit, "Goes", "x"), (BuildType.Path, "Moves on a path", "right") })
        {
            var b = Btn(name, icon);
            b.Margin = new Thickness(2);
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.IsEnabled = sel.Count > 0;
            b.Click += (_, _) => { vm.AddBuild(type); BuildInspector(true); };
            adds.Children.Add(b);
        }
        s.Children.Add(adds);

        var plan = SlideMotion.Plan(slide);
        // Plan leaves out builds whose object has gone; line the rest up with the list.
        var stepOf = new int[vm.Builds.Count];
        var ids = slide.Objects.Select(o => o.Id).ToHashSet();
        for (int i = 0, k = 0; i < vm.Builds.Count; i++)
            stepOf[i] = ids.Contains(vm.Builds[i].ObjectId) && k < plan.Count ? plan[k++].Step : 0;
        s.Children.Add(Label(vm.Builds.Count == 0 ? "ORDER" : $"ORDER · {SlideMotion.Steps(slide)} CLICK{(SlideMotion.Steps(slide) == 1 ? "" : "S")}"));
        if (vm.Builds.Count == 0)
        {
            s.Children.Add(new TextBlock { Text = "No animations on this slide.", FontSize = 12, Foreground = Res("Text3") });
            return;
        }
        for (var i = 0; i < vm.Builds.Count; i++)
        {
            var n = i;
            var b = vm.Builds[i];
            var obj = slide.Objects.FirstOrDefault(o => o.Id == b.ObjectId);
            var picked = vm.PickedBuild == i;
            var colour = b.Type switch { BuildType.Entrance => "PreviewBrush", BuildType.Emphasis => "Accent", BuildType.Exit => "Live", _ => "Text2" };
            var head = new Button
            {
                Background = picked ? Res("TintAccent") : Res("Surface2"), BorderBrush = picked ? Res("Accent") : Res("Line"), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 6),
                Content = new DockPanel
                {
                    Children =
                    {
                        new Border
                        {
                            [DockPanel.DockProperty] = Dock.Left, Width = 26, Height = 22, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 8, 0),
                            Background = b.Start == BuildStart.OnClick ? Res(colour) : Brushes.Transparent, BorderBrush = Res(colour), BorderThickness = new Thickness(1),
                            Child = new TextBlock
                            {
                                Text = b.Start == BuildStart.OnClick ? $"{stepOf[n]}" : b.Start == BuildStart.WithPrevious ? "+" : "»",
                                FontSize = 11, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                                Foreground = b.Start == BuildStart.OnClick ? Brushes.Black : Res(colour),
                            },
                        },
                        new StackPanel
                        {
                            Children =
                            {
                                new TextBlock { Text = $"{SlideMotion.Name(b.Effect)} · {obj?.Name ?? "(gone)"}", FontSize = 12.5, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                                new TextBlock { Text = $"{SlideMotion.StartName(b.Start)} · {b.Ms / 1000.0:0.0} s{(b.DelayMs > 0 ? $" after {b.DelayMs / 1000.0:0.0} s" : "")}", FontSize = 11, Foreground = Res("Text3") },
                            },
                        },
                    },
                },
            };
            head.Click += (_, _) => { vm.PickBuild(vm.PickedBuild == n ? -1 : n); BuildInspector(true); };
            s.Children.Add(head);
            if (!picked) continue;

            var box = new StackPanel { Spacing = 6, Margin = new Thickness(8, 2, 0, 8) };
            var effects = SlideMotion.EffectsFor(b.Type);
            if (effects.Count > 1)
                box.Children.Add(Row(Field("Effect"), Choice(effects.Select(SlideMotion.Name).ToList(), Math.Max(0, effects.ToList().IndexOf(b.Effect)), k => vm.EditBuild(n, x => x with { Effect = effects[k] }))));
            box.Children.Add(Row(Field("Starts"), Choice(["On click", "With the one before", "After the one before"], (int)b.Start, k => vm.EditBuild(n, x => x with { Start = (BuildStart)k }))));
            box.Children.Add(Row(Field("Length"), Slide(b.Ms / 1000.0, 0.1, 5, v => vm.EditBuild(n, x => x with { Ms = (int)Math.Round(v * 1000) }, "build-ms" + n), "0.0 s")));
            box.Children.Add(Row(Field("Wait"), Slide(b.DelayMs / 1000.0, 0, 5, v => vm.EditBuild(n, x => x with { DelayMs = (int)Math.Round(v * 1000) }, "build-delay" + n), "0.0 s")));
            if (b.Effect is BuildEffect.FlyIn or BuildEffect.FlyOut or BuildEffect.WipeIn or BuildEffect.WipeOut)
                box.Children.Add(Row(Field("From"), Choice(["The left", "The right", "The top", "The bottom"], (int)b.Direction, k => vm.EditBuild(n, x => x with { Direction = (MotionDirection)k }))));
            if (b.Type == BuildType.Path)
            {
                var end = b.Path is { Count: > 0 } p ? p[^1] : new PathPoint(0.2, 0);
                box.Children.Add(Row(Field("Path"), Wrap(
                    Act("Straight", () => vm.EditBuild(n, x => x with { Path = SlideMotion.LinePath(end.X, end.Y) }), true),
                    Act("Curve", () => vm.EditBuild(n, x => x with { Path = SlideMotion.ArcPath(end.X, end.Y) }), true))));
                box.Children.Add(new TextBlock { Text = "Drag the green dot on the slide to where it should end. Shift keeps it straight across or down.", FontSize = 12, Foreground = Res("Text3"), TextWrapping = TextWrapping.Wrap });
            }
            box.Children.Add(Wrap(
                Act("Earlier", () => vm.MoveBuild(n, -1), n > 0),
                Act("Later", () => vm.MoveBuild(n, 1), n < vm.Builds.Count - 1),
                Act("Remove", () => vm.RemoveBuild(n), true)));
            s.Children.Add(box);
        }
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
        // Any colour: the full colour panel, with the eyedropper. The choice applies when the panel closes.
        var more = new Button
        {
            Width = 22, Height = 22, Padding = new Thickness(0), CornerRadius = new CornerRadius(5), Background = Res("Surface2"),
            BorderBrush = Res("Line"), BorderThickness = new Thickness(1),
            Content = new Icon { Kind = "palette", Width = 13, Height = 13 },
        };
        ToolTip.SetTip(more, "More colours and the eyedropper");
        more.Click += (_, _) =>
        {
            var panel = new ColourPanel(current);
            var fly = new Flyout { Content = panel, Placement = PlacementMode.BottomEdgeAlignedLeft };
            fly.Closed += (_, _) =>
            {
                panel.Remember();
                if (!string.Equals(panel.Current, current, StringComparison.OrdinalIgnoreCase)) set(panel.Current);
            };
            fly.ShowAt(more);
        };
        wrap.Children.Add(more);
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
