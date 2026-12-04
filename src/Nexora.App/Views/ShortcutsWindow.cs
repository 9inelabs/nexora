using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Nexora.App.Controls;
using Nexora.App.Services;
using Nexora.Core.Model;

namespace Nexora.App.Views;

/// <summary>
/// Keyboard shortcuts for this PC: a key (F9, Ctrl+Shift+S…) that runs a macro, moves through the service order
/// or clears the screens. Each PC keeps its own, so the booth keyboard and a USB pad can differ.
/// </summary>
public sealed class ShortcutsWindow : Window
{
    private readonly List<Shortcut> _list;
    private readonly List<(string Action, string Name)> _actions;
    private readonly StackPanel _rows;
    private readonly ComboBox _action;
    private readonly Button _keyButton;
    private readonly TextBlock _status;
    private string? _gesture;
    private bool _capturing;

    public ShortcutsWindow()
    {
        Title = "NEXORA · Keyboard shortcuts";
        Width = 720;
        Height = 560;
        MinWidth = 600;
        MinHeight = 420;
        Background = (IBrush?)Application.Current?.FindResource("Ground") ?? Brushes.Black;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _list = Shortcuts.Instance.List.ToList();
        var macros = AppServices.Instance.Live.Macros;
        _actions = [.. macros.Select(m => (ShortcutActions.MacroPrefix + m.Id, "Macro: " + m.Name)), .. ShortcutActions.Fixed];

        _rows = new StackPanel { Spacing = 2 };
        _action = new ComboBox { ItemsSource = _actions.Select(a => a.Name).ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        _keyButton = new Button { Content = "Press to set the key", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        _keyButton.Click += (_, _) => { _capturing = true; _keyButton.Content = "Now press the key…"; _keyButton.Classes.Add("primary"); };
        var add = new Button { Content = "Add shortcut", Classes = { "small" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        add.Click += (_, _) => Add();
        _status = new TextBlock { Classes = { "faint", "small" }, TextWrapping = TextWrapping.Wrap };
        var done = new Button { Content = "Save and close", Classes = { "primary" }, HorizontalAlignment = HorizontalAlignment.Right };
        done.Click += (_, _) => { Shortcuts.Instance.Set(_list); Close(); };

        Content = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto"),
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = "Keyboard shortcuts on this PC", Classes = { "h2" } },
                new TextBlock
                {
                    Text = "Use function keys (F9 to F12) or Ctrl, Alt or Shift with a letter. Keys the sections already use, like the arrows and Space, are kept for them.",
                    Classes = { "faint", "small" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12),
                }.Also(t => Grid.SetRow(t, 1)),
                new Border { Classes = { "card" }, Padding = new Thickness(8), Child = new ScrollViewer { Content = _rows } }.Also(b => Grid.SetRow(b, 2)),
                new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,10,180,10,Auto"), Margin = new Thickness(0, 12, 0, 6),
                    Children = { _action, _keyButton.Also(b => Grid.SetColumn(b, 2)), add.Also(b => Grid.SetColumn(b, 4)) },
                }.Also(g => Grid.SetRow(g, 3)),
                new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                    Children = { _status, done.Also(b => Grid.SetColumn(b, 1)) },
                }.Also(g => Grid.SetRow(g, 4)),
            },
        };
        AddHandler(KeyDownEvent, OnKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Refresh();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (!_capturing) return;
        if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
        e.Handled = true;
        _capturing = false;
        _keyButton.Classes.Remove("primary");
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None) { _keyButton.Content = _gesture ?? "Press to set the key"; return; }
        var g = new KeyGesture(e.Key, e.KeyModifiers).ToString();
        if (ShortcutActions.IsReserved(g))
        {
            _status.Text = $"{g} is already used by the sections or for typing. Try F9 to F12, or Ctrl+Shift with a letter.";
            _keyButton.Content = _gesture ?? "Press to set the key";
            return;
        }
        _gesture = g;
        _keyButton.Content = g;
        _status.Text = "";
    }

    private void Add()
    {
        if (_gesture is null) { _status.Text = "Set the key first."; return; }
        if (_action.SelectedIndex < 0) return;
        var action = _actions[_action.SelectedIndex].Action;
        _list.RemoveAll(s => s.Gesture.Equals(_gesture, StringComparison.OrdinalIgnoreCase));
        _list.Add(new Shortcut(_gesture, action));
        _gesture = null;
        _keyButton.Content = "Press to set the key";
        Refresh();
    }

    private void Refresh()
    {
        _rows.Children.Clear();
        if (_list.Count == 0)
            _rows.Children.Add(new TextBlock { Text = "No shortcuts yet.", Classes = { "faint" }, Margin = new Thickness(8) });
        var macros = AppServices.Instance.Live.Macros;
        foreach (var s in _list.OrderBy(x => x.Gesture))
        {
            var shortcut = s;
            var remove = new Button { Content = "Remove", Classes = { "ghost", "small" } };
            remove.Click += (_, _) => { _list.Remove(shortcut); Refresh(); };
            _rows.Children.Add(new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("160,*,Auto"), Margin = new Thickness(4, 2),
                Children =
                {
                    new Border
                    {
                        Classes = { "chip" }, HorizontalAlignment = HorizontalAlignment.Left,
                        Child = new TextBlock { Text = s.Gesture, FontWeight = FontWeight.SemiBold },
                    },
                    new TextBlock { Text = ShortcutActions.Name(s.Action, macros), VerticalAlignment = VerticalAlignment.Center }.Also(t => Grid.SetColumn(t, 1)),
                    remove.Also(b => Grid.SetColumn(b, 2)),
                },
            });
        }
    }
}
