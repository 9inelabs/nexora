using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Nexora.App.Controls;
using Nexora.App.Services;
using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.App.Views;

/// <summary>
/// Builds a macro: a name, a colour and up to twenty steps that run in order when its button, key, MIDI pad or
/// network trigger is pressed.
/// </summary>
public sealed class MacroEditorWindow : Window
{
    public static readonly (string Name, string Hex)[] Colours =
        [("Gold", "#E9C77E"), ("Sky", "#8EC5FF"), ("Green", "#7FD1A6"), ("Rose", "#FF8FA3"), ("Violet", "#B8A2FF"), ("Grey", "#C8CAD0")];

    private readonly Macro _original;
    private readonly List<MacroStep> _steps;
    private readonly TextBox _name;
    private readonly ComboBox _colour;
    private readonly StackPanel _list;
    private readonly TextBlock _count;
    private readonly ComboBox _kind;
    private readonly TextBlock _targetLabel;
    private readonly ComboBox _target;
    private readonly TextBlock _screenLabel;
    private readonly ComboBox _screen;
    private readonly ComboBox _onOff;
    private readonly TextBlock _actionLabel;
    private readonly ComboBox _action;
    private readonly TextBlock _waitLabel;
    private readonly NumericUpDown _wait;
    private readonly TextBlock _status;
    private int _picked = -1;
    private List<(string Id, string Name)> _targets = [];

    /// <summary>The macro to save; null when nothing changed.</summary>
    public Macro? Result { get; private set; }
    public bool Deleted { get; private set; }

    public MacroEditorWindow(Macro macro)
    {
        _original = macro;
        _steps = macro.Steps.ToList();
        Title = "NEXORA · Macro";
        Width = 980;
        Height = 640;
        MinWidth = 820;
        MinHeight = 500;
        Background = Res("Ground") ?? Brushes.Black;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _name = new TextBox { Text = macro.Name, MaxLength = 40, Watermark = "Sermon, Walk-in, Offering…" };
        _colour = new ComboBox { ItemsSource = Colours.Select(c => c.Name).ToList(), HorizontalAlignment = HorizontalAlignment.Stretch };
        _colour.SelectedIndex = Math.Max(0, Array.FindIndex(Colours, c => c.Hex.Equals(macro.Colour, StringComparison.OrdinalIgnoreCase)));
        _list = new StackPanel { Spacing = 2 };
        _count = new TextBlock { Classes = { "faint", "small" } };
        var left = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
            Children =
            {
                new TextBlock { Text = "Macro", Classes = { "h2" }, Margin = new Thickness(0, 0, 0, 10) },
                new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,12,160"), Margin = new Thickness(0, 0, 0, 12),
                    Children =
                    {
                        new StackPanel { Spacing = 6, Children = { new TextBlock { Text = "Name", Classes = { "label" } }, _name } },
                        new StackPanel { Spacing = 6, Children = { new TextBlock { Text = "Button colour", Classes = { "label" } }, _colour } }.Also(p => Grid.SetColumn(p, 2)),
                    },
                }.Also(g => Grid.SetRow(g, 1)),
                new Border { Classes = { "card" }, Padding = new Thickness(8), Child = new ScrollViewer { Content = _list } }.Also(b => Grid.SetRow(b, 2)),
                _count.Also(t => { Grid.SetRow(t, 3); t.Margin = new Thickness(2, 8, 0, 0); }),
            },
        };

        _kind = new ComboBox { ItemsSource = MacroText.Kinds.Select(MacroText.KindName).ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        _kind.SelectionChanged += (_, _) => FillFields();
        _targetLabel = new TextBlock { Classes = { "label" } };
        _target = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        _screenLabel = new TextBlock { Text = "Screen", Classes = { "label" } };
        var screens = AppServices.Instance.Live.Snapshot.Screens;
        _screen = new ComboBox
        {
            ItemsSource = new[] { "Every screen" }.Concat(screens.Select(s => s.Name)).ToList(), SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        _onOff = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, SelectedIndex = 0 };
        _actionLabel = new TextBlock { Text = "Action", Classes = { "label" } };
        _action = new ComboBox { ItemsSource = MacroText.Actions.Select(MacroText.ActionName).ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        _waitLabel = new TextBlock { Text = "Seconds", Classes = { "label" } };
        _wait = new NumericUpDown { Minimum = 0.1m, Maximum = 60, Increment = 0.5m, Value = 1, FormatString = "0.#", HorizontalAlignment = HorizontalAlignment.Stretch };
        var add = new Button { Content = "Add this step", Classes = { "small" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        add.Click += (_, _) => Add();

        var save = new Button { Content = "Save macro", Classes = { "primary" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        save.Click += (_, _) => Save();
        var delete = new Button { Content = "Delete this macro", Classes = { "link", "small" }, IsVisible = macro.Id.Length > 0 };
        delete.Click += (_, _) => { Deleted = true; Close(); };
        _status = new TextBlock { Classes = { "faint", "small" }, TextWrapping = TextWrapping.Wrap };

        var right = new ScrollViewer
        {
            Width = 320,
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "Add a step", Classes = { "h3" } },
                    new TextBlock { Text = "What", Classes = { "label" } }, _kind,
                    _targetLabel, _target, _onOff,
                    _actionLabel, _action,
                    _screenLabel, _screen,
                    _waitLabel, _wait,
                    add,
                    new Border { Classes = { "hairline" }, Margin = new Thickness(0, 6) },
                    save, delete, _status,
                    new TextBlock
                    {
                        Text = "Steps run top to bottom, at once unless there is a Wait. A macro can also run from a key, a MIDI pad, the phone remote or a network trigger.",
                        Classes = { "faint", "small" }, TextWrapping = TextWrapping.Wrap,
                    },
                },
            },
        };

        Content = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,20,Auto"),
            Margin = new Thickness(20),
            Children = { left, right.Also(r => Grid.SetColumn(r, 2)) },
        };
        FillFields();
        RefreshList();
    }

    private static IBrush? Res(string key) => (IBrush?)Application.Current?.FindResource(key);

    private MacroStepKind Kind => MacroText.Kinds[Math.Max(0, _kind.SelectedIndex)];

    /// <summary>The things a step of each kind can pick.</summary>
    public static List<(string Id, string Name)> TargetsFor(MacroStepKind kind)
    {
        var live = AppServices.Instance.Live;
        return kind switch
        {
            MacroStepKind.Look => [(Look.NormalId, "Normal"), .. live.Looks.Select(l => (l.Id, l.Name))],
            MacroStepKind.Prop => live.Props.Select(p => (p.Id, p.Name)).ToList(),
            MacroStepKind.Message => live.MessageTemplates.Select(m => (m.Id, m.Name)).ToList(),
            MacroStepKind.PlayMedia => (live.Library?.MediaBin ?? []).Select(m => (m.File, m.Title)).ToList(),
            MacroStepKind.Breaker => live.Breakers.Select(b => (b.Id, b.Name)).ToList(),
            _ => [],
        };
    }

    /// <summary>A step in plain words, with names looked up.</summary>
    public static string Describe(MacroStep s)
    {
        var screens = AppServices.Instance.Live.Snapshot.Screens;
        return MacroText.Describe(s,
            (k, id) => TargetsFor(k).FirstOrDefault(t => t.Id == id).Name ?? "(missing)",
            id => id is null ? "every screen" : screens.FirstOrDefault(x => x.Id == id)?.Name ?? "(missing screen)");
    }

    private void FillFields()
    {
        var k = Kind;
        _targets = TargetsFor(k);
        _target.ItemsSource = _targets.Select(t => t.Name).ToList();
        _target.SelectedIndex = _targets.Count > 0 ? 0 : -1;
        _targetLabel.Text = k switch
        {
            MacroStepKind.Look => "Look",
            MacroStepKind.Prop => _targets.Count > 0 ? "Prop" : "Prop (make one in the Props tab first)",
            MacroStepKind.Message => _targets.Count > 0 ? "Message" : "Message (make one in the Messages tab first)",
            MacroStepKind.PlayMedia => _targets.Count > 0 ? "File from the media bin" : "File (add one to the media bin first)",
            MacroStepKind.Breaker => _targets.Count > 0 ? "Breaker" : "Breaker (add one in the Breakers tab first)",
            _ => "",
        };
        _targetLabel.IsVisible = _target.IsVisible = MacroText.HasTarget(k);
        _onOff.IsVisible = k is MacroStepKind.Prop or MacroStepKind.Message or MacroStepKind.Breaker;
        _onOff.ItemsSource = k switch
        {
            MacroStepKind.Prop => new[] { "Put it up", "Take it down" },
            MacroStepKind.Breaker => new[] { "Put it up", "Take the breaker down" },
            _ => new[] { "Show it", "Take messages off" },
        };
        _onOff.SelectedIndex = 0;
        _actionLabel.IsVisible = _action.IsVisible = k == MacroStepKind.Screen;
        _screenLabel.IsVisible = _screen.IsVisible = MacroText.HasScreen(k);
        _waitLabel.IsVisible = _wait.IsVisible = k == MacroStepKind.Wait;
    }

    private void Add()
    {
        if (_steps.Count >= Macro.MaxSteps) { _status.Text = $"A macro holds up to {Macro.MaxSteps} steps."; return; }
        var k = Kind;
        string? target = null;
        if (MacroText.HasTarget(k))
        {
            if (_target.SelectedIndex < 0 || _target.SelectedIndex >= _targets.Count) { _status.Text = "Pick one from the list first."; return; }
            target = _targets[_target.SelectedIndex].Id;
        }
        var screens = AppServices.Instance.Live.Snapshot.Screens;
        var screenId = MacroText.HasScreen(k) && _screen.SelectedIndex > 0 && _screen.SelectedIndex - 1 < screens.Count ? screens[_screen.SelectedIndex - 1].Id : null;
        var step = new MacroStep(k, target, screenId, _onOff.SelectedIndex != 1,
            k == MacroStepKind.Screen ? MacroText.Actions[Math.Max(0, _action.SelectedIndex)] : ScreenAction.ClearAll,
            k == MacroStepKind.Wait ? (int)((_wait.Value ?? 1) * 1000) : 0);
        var at = _picked >= 0 ? _picked + 1 : _steps.Count;
        _steps.Insert(at, step.Clamped());
        _picked = at;
        _status.Text = "";
        RefreshList();
    }

    private void RefreshList()
    {
        _list.Children.Clear();
        if (_steps.Count == 0)
            _list.Children.Add(new TextBlock { Text = "No steps yet. Add them on the right.", Classes = { "faint" }, Margin = new Thickness(8) });
        for (var i = 0; i < _steps.Count; i++)
        {
            var index = i;
            var row = new Button
            {
                Classes = { "row" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("28,*,Auto"),
                    Children =
                    {
                        new TextBlock { Text = (i + 1).ToString(), Classes = { "faint", "small" }, VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = Describe(_steps[i]), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }.Also(t => Grid.SetColumn(t, 1)),
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal, Spacing = 2, IsVisible = i == _picked,
                            Children = { Small("↑", () => Move(index, -1)), Small("↓", () => Move(index, 1)), Small("✕", () => Remove(index)) },
                        }.Also(p => Grid.SetColumn(p, 2)),
                    },
                },
            };
            if (i == _picked) row.Classes.Add("on");
            row.Click += (_, _) => { _picked = _picked == index ? -1 : index; RefreshList(); };
            _list.Children.Add(row);
        }
        var wait = _steps.Where(s => s.Kind == MacroStepKind.Wait).Sum(s => s.Ms);
        _count.Text = $"{_steps.Count} of {Macro.MaxSteps} steps" + (wait > 0 ? $" · takes about {wait / 1000.0:0.#} s" : "");
    }

    private static Button Small(string text, Action act)
    {
        var b = new Button { Content = text, Classes = { "ghost", "small" }, Padding = new Thickness(7, 2) };
        b.Click += (_, e) => { e.Handled = true; act(); };
        return b;
    }

    private void Move(int i, int by)
    {
        var j = i + by;
        if (j < 0 || j >= _steps.Count) return;
        (_steps[i], _steps[j]) = (_steps[j], _steps[i]);
        _picked = j;
        RefreshList();
    }

    private void Remove(int i)
    {
        _steps.RemoveAt(i);
        _picked = -1;
        RefreshList();
    }

    private void Save()
    {
        var name = (_name.Text ?? "").Trim();
        if (name.Length == 0) { _status.Text = "Give the macro a name."; return; }
        if (_steps.Count == 0) { _status.Text = "Add at least one step."; return; }
        var id = _original.Id.Length > 0 ? _original.Id : Guid.NewGuid().ToString("N")[..12];
        Result = new Macro(id, name, _steps.ToList(), Colours[Math.Max(0, _colour.SelectedIndex)].Hex).Clamped();
        Close();
    }
}
