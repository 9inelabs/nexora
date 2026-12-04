using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Nexora.App.Services;

namespace Nexora.App.Controls;

/// <summary>
/// Makes a section's columns behave like a pro tool's panels: drag a <see cref="GridSplitter"/> to resize, double-click
/// it to fold the side panel away (and again to bring it back), and the widths are kept for this PC. When the window is
/// too narrow for every panel at its width, the side panels give up room (down to their MinWidth) so the middle never
/// disappears and nothing overlaps.
/// <code>&lt;Grid c:Panels.Name="lyrics" ColumnDefinitions="320,8,*,8,430"&gt; … &lt;GridSplitter Grid.Column="1" /&gt;</code>
/// Fixed-width columns are the panels; a column holding a GridSplitter is a handle; star columns are the middle.
/// </summary>
public static class Panels
{
    public static readonly AttachedProperty<string?> NameProperty = AvaloniaProperty.RegisterAttached<Grid, string?>("Name", typeof(Panels));
    /// <summary>The narrowest the middle (star) columns may get before side panels shrink. Default 320.</summary>
    public static readonly AttachedProperty<double> MiddleMinProperty = AvaloniaProperty.RegisterAttached<Grid, double>("MiddleMin", typeof(Panels), 320);

    public static string? GetName(Grid g) => g.GetValue(NameProperty);
    public static void SetName(Grid g, string? v) => g.SetValue(NameProperty, v);
    public static double GetMiddleMin(Grid g) => g.GetValue(MiddleMinProperty);
    public static void SetMiddleMin(Grid g, double v) => g.SetValue(MiddleMinProperty, v);

    private static readonly AttachedProperty<State?> StateProperty = AvaloniaProperty.RegisterAttached<Grid, State?>("State", typeof(Panels));

    static Panels()
    {
        NameProperty.Changed.AddClassHandler<Grid>((g, e) =>
        {
            if (e.NewValue is string && g.GetValue(StateProperty) is null)
            {
                var s = new State(g);
                g.SetValue(StateProperty, s);
            }
        });
    }

    /// <summary>The panels' wanted widths and fold state for one grid.</summary>
    private sealed class State
    {
        private readonly Grid _g;
        private readonly Dictionary<int, double> _want = [];
        private readonly Dictionary<int, double> _min = [];
        private readonly Dictionary<int, double> _default = [];
        private bool _started, _fitting;

        public State(Grid g)
        {
            _g = g;
            g.AttachedToVisualTree += (_, _) =>
            {
                Start();
                DisplayPrefs.Instance.PropertyChanged += OnPrefs;
            };
            g.DetachedFromVisualTree += (_, _) => DisplayPrefs.Instance.PropertyChanged -= OnPrefs;
            g.AddHandler(Thumb.DragCompletedEvent, OnDragCompleted, RoutingStrategies.Bubble, handledEventsToo: true);
            g.AddHandler(InputElement.DoubleTappedEvent, OnDoubleTapped, RoutingStrategies.Bubble, handledEventsToo: true);
            g.PropertyChanged += (_, e) => { if (e.Property == Visual.BoundsProperty) Fit(); };
        }

        private string Key(int col) => $"{GetName(_g)}:{col}";

        private bool IsHandle(int col) => _g.Children.Any(c => c is GridSplitter && Grid.GetColumn(c) == col);

        private IEnumerable<int> PanelColumns()
        {
            for (var i = 0; i < _g.ColumnDefinitions.Count; i++)
                if (_g.ColumnDefinitions[i].Width.IsAbsolute && !IsHandle(i)) yield return i;
        }

        private void Start()
        {
            if (_started) return;
            _started = true;
            foreach (var c in PanelColumns())
            {
                var def = _g.ColumnDefinitions[c];
                _default[c] = def.Width.Value;
                _min[c] = def.MinWidth > 0 ? def.MinWidth : Math.Min(def.Width.Value, 200);
                _want[c] = Math.Max(_min[c], DisplayPrefs.Instance.PanelWidth(Key(c)) ?? def.Width.Value);
                if (DisplayPrefs.Instance.IsFolded(Key(c))) Fold(c, true, save: false);
            }
            foreach (var s in _g.Children.OfType<GridSplitter>())
            {
                if (ToolTip.GetTip(s) is null) ToolTip.SetTip(s, "Drag to resize · double-click to fold the panel away");
                s.Classes.Add("panel");
            }
            Fit();
        }

        /// <summary>Reset panel sizes: back to the layout's own widths, nothing folded.</summary>
        private void OnPrefs(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(DisplayPrefs.Panels)) return;
            foreach (var c in _default.Keys)
            {
                _want[c] = _default[c];
                Fold(c, false, save: false);
            }
        }

        private bool Folded(int c) => DisplayPrefs.Instance.IsFolded(Key(c));

        /// <summary>Gives each open panel its wanted width, or less when the window is too narrow (never under its MinWidth).</summary>
        private void Fit()
        {
            if (!_started || _fitting || _g.Bounds.Width <= 0) return;
            _fitting = true;
            try
            {
                var open = _want.Keys.Where(c => !Folded(c)).ToList();
                var fixedOther = 0.0;
                for (var i = 0; i < _g.ColumnDefinitions.Count; i++)
                    if (IsHandle(i) && _g.ColumnDefinitions[i].Width.IsAbsolute) fixedOther += _g.ColumnDefinitions[i].Width.Value;
                var room = _g.Bounds.Width - fixedOther - GetMiddleMin(_g);
                var want = open.Sum(c => _want[c]);
                var k = want > room && want > 0 ? Math.Max(0, room) / want : 1;
                foreach (var c in open)
                {
                    var w = Math.Max(_min[c], Math.Floor(_want[c] * k));
                    var def = _g.ColumnDefinitions[c];
                    if (Math.Abs(def.Width.Value - w) > 0.5) def.Width = new GridLength(w);
                }
            }
            finally { _fitting = false; }
        }

        private void OnDragCompleted(object? sender, VectorEventArgs e)
        {
            if (e.Source is not GridSplitter) return;
            foreach (var c in _want.Keys.ToList())
            {
                if (Folded(c)) continue;
                var w = _g.ColumnDefinitions[c].ActualWidth;
                if (w <= 0 || Math.Abs(w - _want[c]) < 1) continue;
                _want[c] = Math.Max(_min[c], w);
                DisplayPrefs.Instance.SetPanelWidth(Key(c), _want[c]);
            }
            Fit();
        }

        private void OnDoubleTapped(object? sender, TappedEventArgs e)
        {
            if (e.Source is not Visual v || v.FindAncestorOfType<GridSplitter>(includeSelf: true) is not { } s || s.Parent != _g) return;
            var at = Grid.GetColumn(s);
            // Fold the panel on the far side of the handle from the middle (side panels sit at the edges).
            var star = Enumerable.Range(0, _g.ColumnDefinitions.Count).FirstOrDefault(c => _g.ColumnDefinitions[c].Width.IsStar, -1);
            var target = star > at
                ? Enumerable.Range(0, at).Reverse().FirstOrDefault(c => _want.ContainsKey(c), -1)
                : Enumerable.Range(at + 1, Math.Max(0, _g.ColumnDefinitions.Count - at - 1)).FirstOrDefault(c => _want.ContainsKey(c), -1);
            if (target < 0) return;
            Fold(target, !Folded(target), save: true);
            e.Handled = true;
        }

        private void Fold(int c, bool fold, bool save)
        {
            var def = _g.ColumnDefinitions[c];
            // A style hides folded children (so a panel's own IsVisible binding still works when it is open).
            foreach (var child in _g.Children.Where(x => Grid.GetColumn(x) == c && x is not GridSplitter)) child.Classes.Set("panel-folded", fold);
            if (fold)
            {
                def.MinWidth = 0;
                def.Width = new GridLength(0);
            }
            else
            {
                def.MinWidth = _min[c];
                def.Width = new GridLength(_want[c]);
            }
            if (save) DisplayPrefs.Instance.SetFolded(Key(c), fold);
            Fit();
        }
    }
}
