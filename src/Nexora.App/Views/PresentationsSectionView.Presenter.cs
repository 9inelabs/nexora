using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Nexora.App.Controls;
using Nexora.Core.Model;

namespace Nexora.App.Views;

public sealed partial class PresentationsSectionView
{
    private Border? _nowFrame, _nextFrame;
    private TextBlock? _nowLabel, _nextLabel, _notesText, _elapsed, _clock, _onAir;
    private StackPanel? _strip;
    private Button? _nextBtn;

    private Control BuildPresenter()
    {
        var vm = _vm!;
        _elapsed = new TextBlock { FontFamily = OverlayRenderer.Mono, FontSize = 18, VerticalAlignment = VerticalAlignment.Center };
        _clock = new TextBlock { FontFamily = OverlayRenderer.Mono, FontSize = 18, Foreground = Res("Text2"), VerticalAlignment = VerticalAlignment.Center };
        _onAir = new TextBlock { FontWeight = FontWeight.Bold, FontSize = 11, LetterSpacing = 1, VerticalAlignment = VerticalAlignment.Center };
        Control Pill(string label, TextBlock value) => new Border
        {
            Background = Res("Surface2"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeight.Bold, Foreground = Res("Text3"), VerticalAlignment = VerticalAlignment.Center }, value } },
        };
        var black = Btn("Take down", "takedown", "small takedown", "Clear the presentation from the screens (B)");
        black.Click += async (_, _) => await vm.TakeDownAsync();
        var edit = Btn("Back to editing", "edit", "small", "Leave the presenter view (Esc). What is on the screens stays.");
        edit.Click += (_, _) => vm.StopPresenting();
        var top = new DockPanel { LastChildFill = false };
        var leftTop = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 12,
            Children =
            {
                new Border { CornerRadius = new CornerRadius(99), Padding = new Thickness(10, 4), Background = Res("TintLive"), Child = _onAir },
                new TextBlock { Text = vm.Deck?.Title ?? "", FontFamily = (FontFamily?)Application.Current?.FindResource("FontDisplay") ?? FontFamily.Default, FontSize = 16, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
            },
        };
        var rightTop = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Pill("ELAPSED", _elapsed), Pill("CLOCK", _clock), black, edit } };
        DockPanel.SetDock(rightTop, Dock.Right);
        top.Children.Add(rightTop);
        top.Children.Add(leftTop);

        _nowLabel = new TextBlock { FontSize = 11, FontWeight = FontWeight.Bold, LetterSpacing = 1.1, Foreground = Res("Live") };
        _nowFrame = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, BorderBrush = Res("Live"), BorderThickness = new Thickness(2.5) };
        var back = Btn("Back", "left", "", "Previous slide (Left, Page Up)");
        back.Padding = new Thickness(18, 10);
        back.Click += async (_, _) => await vm.StepAsync(-1);
        _nextBtn = Btn("Next slide", "right", "primary", "Next slide (Right, Space, Page Down, a clicker)");
        _nextBtn.Padding = new Thickness(18, 10);
        _nextBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        _nextBtn.HorizontalContentAlignment = HorizontalAlignment.Center;
        _nextBtn.Click += async (_, _) => await vm.StepAsync(1);
        var buttons = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10 };
        buttons.Children.Add(back);
        Grid.SetColumn(_nextBtn, 1);
        buttons.Children.Add(_nextBtn);
        var hint = new TextBlock { Text = "Arrow keys, space or a clicker", FontSize = 12, Foreground = Res("Text3"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(hint, 2);
        buttons.Children.Add(hint);
        var nowCol = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 10 };
        nowCol.Children.Add(_nowLabel);
        var nowHost = new Viewbox { Stretch = Stretch.Uniform, Child = _nowFrame, VerticalAlignment = VerticalAlignment.Top };
        Grid.SetRow(nowHost, 1);
        nowCol.Children.Add(nowHost);
        Grid.SetRow(buttons, 2);
        nowCol.Children.Add(buttons);

        _nextLabel = new TextBlock { FontSize = 11, FontWeight = FontWeight.Bold, LetterSpacing = 1.1, Foreground = Res("PreviewBrush") };
        _nextFrame = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, BorderBrush = Res("PreviewBrush"), BorderThickness = new Thickness(1.5) };
        _notesText = new TextBlock { FontSize = 19, LineHeight = 29, TextWrapping = TextWrapping.Wrap, Foreground = Res("Text1") };
        var notesCard = new Border
        {
            Classes = { "card" }, Padding = new Thickness(16, 14),
            Child = new DockPanel
            {
                Children =
                {
                    new TextBlock { Text = "SPEAKER NOTES", FontSize = 11, FontWeight = FontWeight.Bold, LetterSpacing = 1.1, Foreground = Res("Text3"), Margin = new Thickness(0, 0, 0, 8) }.Also(t => DockPanel.SetDock(t, Dock.Top)),
                    new ScrollViewer { Content = _notesText },
                },
            },
        };
        var stageNote = new Border
        {
            CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10), Background = new SolidColorBrush(Color.Parse("#16202A")),
            Child = new TextBlock
            {
                Text = "The Stage Monitor shows the next slide and these notes with the clock, so the preacher can keep pace.",
                FontSize = 12, Foreground = new SolidColorBrush(Color.Parse("#A9CFF2")), TextWrapping = TextWrapping.Wrap,
            },
        };
        var side = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 10 };
        side.Children.Add(_nextLabel);
        var nextHost = new Viewbox { Stretch = Stretch.Uniform, Child = _nextFrame, MaxHeight = 260, HorizontalAlignment = HorizontalAlignment.Left };
        Grid.SetRow(nextHost, 1);
        side.Children.Add(nextHost);
        Grid.SetRow(notesCard, 2);
        side.Children.Add(notesCard);
        Grid.SetRow(stageNote, 3);
        side.Children.Add(stageNote);

        var middle = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,1.1*"), ColumnSpacing = 20 };
        middle.Children.Add(nowCol);
        Grid.SetColumn(side, 1);
        middle.Children.Add(side);

        _strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var stripScroll = new ScrollViewer { Content = _strip, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

        var page = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 14 };
        page.Children.Add(new Border { Classes = { "card" }, Padding = new Thickness(14, 8), Child = top });
        Grid.SetRow(middle, 1);
        page.Children.Add(middle);
        Grid.SetRow(stripScroll, 2);
        page.Children.Add(stripScroll);
        RefreshPresenter();
        return page;
    }

    private void RefreshPresenter()
    {
        if (_vm?.Deck is not { } deck || _nowFrame is null) return;
        var index = _vm.Showing && _vm.LiveIndex >= 0 ? _vm.LiveIndex : _vm.SlideIndex;
        index = Math.Clamp(index, 0, Math.Max(0, deck.Slides.Count - 1));
        if (deck.Slides.Count == 0) return;
        var now = deck.Slides[index];
        var onScreen = _vm.Showing && _vm.LiveIndex >= 0;
        var steps = SlideMotion.Steps(now);
        var step = onScreen ? _vm.LiveStep : 0;
        _nowFrame.Child = DeckRenderer.AtStep(now, deck.Look, deck.Width, deck.Height, step, live: true);
        var clicks = steps > 0 ? $" · CLICK {step} OF {steps}" : "";
        _nowLabel!.Text = onScreen ? $"ON SCREEN · SLIDE {index + 1} OF {deck.Slides.Count}{clicks}" : $"READY · SLIDE {index + 1} OF {deck.Slides.Count} (NOT ON SCREEN)";
        _nowLabel.Foreground = onScreen ? Res("Live") : Res("Warn");
        _nowFrame.BorderBrush = onScreen ? Res("Live") : Res("Warn");
        _onAir!.Text = onScreen ? "LIVE" : "NOT ON SCREEN";
        _onAir.Foreground = onScreen ? Res("Live") : Res("Warn");
        var next = deck.NextShown(index);
        var build = onScreen && step < steps;
        _nextLabel!.Text = build ? $"NEXT · ANIMATION {step + 1} OF {steps} ON THIS SLIDE"
            : next >= 0 ? $"NEXT · SLIDE {next + 1}" : "NEXT · END OF THE PRESENTATION";
        _nextFrame!.Child = build ? DeckRenderer.AtStep(now, deck.Look, deck.Width, deck.Height, step + 1)
            : next >= 0 ? DeckRenderer.AtStep(deck.Slides[next], deck.Look, deck.Width, deck.Height, 0)
            : new Border { Width = deck.Width, Height = deck.Height, Background = Res("Surface2"), Child = new TextBlock { Text = "The end", FontSize = 90, Foreground = Res("Text3"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        _notesText!.Text = now.Notes.Trim().Length > 0 ? now.Notes : "No notes for this slide.";
        _notesText.Foreground = now.Notes.Trim().Length > 0 ? Res("Text1") : Res("Text3");
        _nextBtn!.IsEnabled = build || next >= 0;
        if (_nextBtn.Content is StackPanel { Children: [_, TextBlock nb] }) nb.Text = build ? "Next animation" : "Next slide";

        _strip!.Children.Clear();
        for (var i = 0; i < deck.Slides.Count; i++)
        {
            var s = deck.Slides[i];
            var n = i;
            var live = i == index && onScreen;
            var isNext = i == next;
            var thumb = new Border
            {
                Width = 140, Height = 140 * deck.Height / deck.Width, CornerRadius = new CornerRadius(5), ClipToBounds = true,
                BorderThickness = new Thickness(live || isNext ? 2.5 : 1),
                BorderBrush = live ? Res("Live") : isNext ? Res("PreviewBrush") : Res("Line"),
                Child = new Viewbox { Stretch = Stretch.Uniform, Child = DeckRenderer.Build(s, deck.Look, deck.Width, deck.Height, live: false) },
            };
            var b = new Button
            {
                Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Opacity = s.Hidden ? 0.45 : 1,
                Content = new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        thumb,
                        new TextBlock { Text = $"{i + 1} · {(live ? "Live" : isNext ? "Next" : s.Hidden ? "Hidden" : "Ready")}", FontSize = 11, Foreground = live ? Res("Live") : isNext ? Res("PreviewBrush") : Res("Text3") },
                    },
                },
            };
            ToolTip.SetTip(b, "Show this slide now");
            b.Click += async (_, _) => await _vm.SendSlideAsync(n);
            _strip.Children.Add(b);
        }
        TickPresenter();
    }

    private void TickPresenter()
    {
        if (_vm is null || _elapsed is null || _clock is null) return;
        var t = _vm.PresentTime;
        _elapsed.Text = t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"mm\:ss");
        _clock.Text = DateTime.Now.ToString("h:mm");
    }
}
