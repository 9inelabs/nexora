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
/// Plans the order of service: songs, readings, media and announcements in the order they happen, with headings
/// between parts. Saved once on the Live Output PC, so every PC sees the same order and the same "now".
/// </summary>
public sealed class ServiceOrderWindow : Window
{
    private static readonly ServiceItemKind[] Kinds = [ServiceItemKind.Song, ServiceItemKind.Scripture, ServiceItemKind.Media, ServiceItemKind.Announcement, ServiceItemKind.Heading];

    private readonly List<ServiceItem> _items;
    private string? _current;
    private readonly TextBox _name;
    private readonly StackPanel _list;
    private readonly TextBlock _count;
    private readonly ComboBox _kind;
    private readonly TextBox _search;
    private readonly ListBox _choices;
    private readonly TextBox _words;
    private readonly TextBlock _wordsLabel;
    private readonly TextBox _note;
    private readonly TextBlock _status;
    private int _picked = -1;
    private readonly StackPanel _pcoPanel;
    private readonly ComboBox _pcoType;
    private readonly ComboBox _pcoPlan;
    private readonly TextBlock _pcoStatus;
    private IReadOnlyList<Nexora.Core.Online.PcoServiceType> _pcoTypes = [];
    private IReadOnlyList<Nexora.Core.Online.PcoPlan> _pcoPlans = [];

    public ServiceOrderWindow()
    {
        Title = "NEXORA · Service order";
        Width = 1080;
        Height = 700;
        MinWidth = 860;
        MinHeight = 520;
        Background = Res("Ground") ?? Brushes.Black;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var order = AppServices.Instance.Live.Service;
        _items = order.Items.ToList();
        _current = order.CurrentId;

        _name = new TextBox { Text = order.Name, MaxLength = 80, Watermark = "Sunday Service, 7 December" };
        _list = new StackPanel { Spacing = 2 };
        _count = new TextBlock { Classes = { "faint", "small" } };
        var left = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
            Children =
            {
                new TextBlock { Text = "Service order", Classes = { "h2" }, Margin = new Thickness(0, 0, 0, 10) },
                new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 12), Children = { new TextBlock { Text = "Name", Classes = { "label" } }, _name } }.Also(p => Grid.SetRow(p, 1)),
                new Border
                {
                    Classes = { "card" }, Padding = new Thickness(8),
                    Child = new ScrollViewer { Content = _list },
                }.Also(b => Grid.SetRow(b, 2)),
                _count.Also(t => { Grid.SetRow(t, 3); t.Margin = new Thickness(2, 8, 0, 0); }),
            },
        };

        // Right: add an item.
        _kind = new ComboBox { ItemsSource = Kinds.Select(ServiceItem.KindName).ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        _kind.SelectionChanged += (_, _) => FillChoices();
        _search = new TextBox { Watermark = "Search", MaxLength = 80 };
        _search.TextChanged += (_, _) => FillChoices();
        _choices = new ListBox { Height = 220, Classes = { "plain" } };
        _choices.DoubleTapped += (_, _) => Add();
        _wordsLabel = new TextBlock { Classes = { "label" } };
        _words = new TextBox { MaxLength = 200 };
        _note = new TextBox { Watermark = "Note (optional): \"Choir leads\", \"Pastor James\"", MaxLength = 300 };
        var add = new Button { Content = "Add to the service", Classes = { "small" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        add.Click += (_, _) => Add();
        var todaySongs = new Button { Content = "Add today's songs", Classes = { "link", "small" } };
        todaySongs.Click += (_, _) => AddTodaysSongs();

        var save = new Button { Content = "Save service order", Classes = { "primary" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        save.Click += async (_, _) => await SaveAsync();
        var clear = new Button { Content = "Start a new order", Classes = { "link", "small" } };
        clear.Click += (_, _) => { _items.Clear(); _picked = -1; _name.Text = ServiceOrder.Empty.Name; RefreshList(); };
        _status = new TextBlock { Classes = { "faint", "small" }, TextWrapping = TextWrapping.Wrap };

        // From Planning Center: pick a service type and a coming plan; the Live Output PC fetches it.
        _pcoType = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Service type" };
        _pcoType.SelectionChanged += (_, _) => AskPlans();
        _pcoPlan = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Plan" };
        _pcoStatus = new TextBlock { Classes = { "faint", "small" }, TextWrapping = TextWrapping.Wrap };
        var pcoImport = new Button { Content = "Use this plan", Classes = { "small" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        pcoImport.Click += async (_, _) => await ImportPlanAsync();
        _pcoPanel = new StackPanel
        {
            Spacing = 8, IsVisible = false,
            Children =
            {
                _pcoType, _pcoPlan, pcoImport, _pcoStatus,
                new TextBlock { Text = "This replaces the order on the left. Songs not in the library yet are added with the words kept in Planning Center.", Classes = { "faint", "small" }, TextWrapping = TextWrapping.Wrap },
            },
        };
        var fromPco = new Button { Content = "From Planning Center", Classes = { "link", "small" } };
        fromPco.Click += (_, _) =>
        {
            _pcoPanel.IsVisible = !_pcoPanel.IsVisible;
            if (_pcoPanel.IsVisible) Ask(new AskPlanningCenter("types"), "Asking Planning Center…");
        };
        AppServices.Instance.Live.PropertyChanged += OnLive;
        Closed += (_, _) => AppServices.Instance.Live.PropertyChanged -= OnLive;

        var right = new ScrollViewer
        {
            Width = 320,
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "Add an item", Classes = { "h3" } },
                    new TextBlock { Text = "What", Classes = { "label" } }, _kind,
                    _search, _choices,
                    _wordsLabel, _words,
                    _note,
                    add, todaySongs,
                    new Border { Classes = { "hairline" }, Margin = new Thickness(0, 6) },
                    fromPco, _pcoPanel,
                    new Border { Classes = { "hairline" }, Margin = new Thickness(0, 6) },
                    save, clear, _status,
                    new TextBlock
                    {
                        Text = "During the service, the Next button in the top bar moves through this order. Each item opens in the preview of its section; nothing goes on screen until it is sent.",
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
        FillChoices();
        RefreshList();
    }

    private static IBrush? Res(string key) => (IBrush?)Application.Current?.FindResource(key);

    private ServiceItemKind Kind => Kinds[Math.Max(0, _kind.SelectedIndex)];

    /// <summary>What can be picked for the chosen kind: songs, media files or announcements; a typed reference or heading otherwise.</summary>
    private void FillChoices()
    {
        var q = (_search.Text ?? "").Trim();
        bool Match(string s) => q.Length == 0 || s.Contains(q, StringComparison.OrdinalIgnoreCase);
        var live = AppServices.Instance.Live;
        List<Choice> list = Kind switch
        {
            ServiceItemKind.Song => AppServices.Instance.Songs.All.Where(s => Match(s.Title) || Match(s.AltTitles) || Match(s.FirstLine))
                .Take(200).Select(s => new Choice(s.Title, s.Id, s.Author)).ToList(),
            ServiceItemKind.Media => (live.Library?.MediaBin ?? []).Where(m => Match(m.Title) || Match(m.Folder ?? ""))
                .Take(300).Select(m => new Choice(m.Title, m.File, m.Folder ?? "")).ToList(),
            ServiceItemKind.Announcement => live.Announcements.Where(a => Match(a.Title))
                .Select(a => new Choice(a.Title.Length > 0 ? a.Title : a.ImageId ?? "Picture", a.Id, a.DateText)).ToList(),
            _ => [],
        };
        var picking = Kind is ServiceItemKind.Song or ServiceItemKind.Media or ServiceItemKind.Announcement;
        _search.IsVisible = _choices.IsVisible = picking;
        _choices.ItemsSource = list;
        if (list.Count > 0) _choices.SelectedIndex = 0;
        _wordsLabel.Text = Kind switch
        {
            ServiceItemKind.Scripture => "Bible reference",
            ServiceItemKind.Heading => "Heading",
            ServiceItemKind.Song => "Arrangement (optional)",
            _ => "Title on the order (optional)",
        };
        _words.Watermark = Kind switch
        {
            ServiceItemKind.Scripture => "John 3:16-18",
            ServiceItemKind.Heading => "Welcome, Worship, Sermon…",
            ServiceItemKind.Song => "As written in the song (for example \"Short\")",
            _ => "",
        };
    }

    private void Add()
    {
        var words = (_words.Text ?? "").Trim();
        var note = (_note.Text ?? "").Trim();
        var id = Guid.NewGuid().ToString("N")[..12];
        ServiceItem? item = null;
        switch (Kind)
        {
            case ServiceItemKind.Scripture:
                if (words.Length == 0) { _status.Text = "Type the Bible reference first."; return; }
                item = new ServiceItem(id, Kind, words, words);
                break;
            case ServiceItemKind.Heading:
                if (words.Length == 0) { _status.Text = "Type the heading first."; return; }
                item = new ServiceItem(id, Kind, words);
                break;
            default:
                if (_choices.SelectedItem is not Choice c) { _status.Text = "Pick one from the list first."; return; }
                item = new ServiceItem(id, Kind, Kind == ServiceItemKind.Song || words.Length == 0 ? c.Title : words, c.Ref,
                    Kind == ServiceItemKind.Song && words.Length > 0 ? words : null);
                break;
        }
        if (note.Length > 0) item = item with { Note = note };
        if (_items.Count >= ServiceOrder.MaxItems) { _status.Text = $"A service order holds up to {ServiceOrder.MaxItems} items."; return; }
        // New items go after the picked one, so filling in the middle of the order is easy.
        var at = _picked >= 0 ? _picked + 1 : _items.Count;
        _items.Insert(at, item);
        _picked = at;
        _words.Text = "";
        _note.Text = "";
        _status.Text = "";
        RefreshList();
    }

    private void AddTodaysSongs()
    {
        var songs = AppServices.Instance.Songs;
        var added = 0;
        foreach (var e in AppServices.Instance.Live.SongList.Entries)
        {
            if (songs.Get(e.SongId) is not { } s || _items.Any(i => i.Kind == ServiceItemKind.Song && i.Ref == s.Id)) continue;
            _items.Add(new ServiceItem(Guid.NewGuid().ToString("N")[..12], ServiceItemKind.Song, s.Title, s.Id, e.Arrangement));
            added++;
        }
        _status.Text = added == 0 ? "Today's songs are already in the order (or the list is empty)." : $"Added {added} song(s) from today's list.";
        RefreshList();
    }

    private void RefreshList()
    {
        _list.Children.Clear();
        var accent = Res("Accent") ?? Brushes.Gold;
        var n = 0;
        for (var i = 0; i < _items.Count; i++)
        {
            var it = _items[i];
            var index = i;
            var heading = it.Kind == ServiceItemKind.Heading;
            if (!heading) n++;
            var up = Small("arrowup", "Move up", () => Move(index, -1));
            var down = Small("arrowdown", "Move down", () => Move(index, 1));
            var remove = Small("trash", "Remove", () => { _items.RemoveAt(index); _picked = Math.Min(_picked, _items.Count - 1); RefreshList(); });
            var sub = heading ? "" : it.Kind == ServiceItemKind.Scripture ? it.Ref ?? "" : ServiceItem.KindName(it.Kind) + (it.Arrangement is { Length: > 0 } a ? " · " + a : "");
            if (it.Note is { Length: > 0 } note) sub += (sub.Length > 0 ? " · " : "") + note;
            if (it.Id == _current) sub += (sub.Length > 0 ? " · " : "") + "now";
            var row = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, heading ? 10 : 6, 6, 6),
                BorderThickness = new Thickness(1),
                BorderBrush = index == _picked ? accent : Brushes.Transparent,
                Background = index == _picked ? Res("TintAccent") : Brushes.Transparent,
                Child = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("28,24,*,Auto"),
                    Children =
                    {
                        new TextBlock { Text = heading ? "" : n.ToString(), Classes = { "mono", "faint" }, FontSize = 11, VerticalAlignment = VerticalAlignment.Center },
                        new Icon { Kind = it.Section is { } k ? Icons.ForSection(k) : "list", Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center }.Also(x => Grid.SetColumn(x, 1)),
                        new StackPanel
                        {
                            Margin = new Thickness(4, 0), Spacing = 1, VerticalAlignment = VerticalAlignment.Center,
                            Children =
                            {
                                new TextBlock { Text = heading ? it.Title.ToUpperInvariant() : it.Title, Classes = { heading ? "eyebrow" : "" }, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                                new TextBlock { Text = sub, Classes = { "faint", "small" }, IsVisible = sub.Length > 0, TextTrimming = TextTrimming.CharacterEllipsis },
                            },
                        }.Also(x => Grid.SetColumn(x, 2)),
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { up, down, remove } }.Also(x => Grid.SetColumn(x, 3)),
                    },
                },
            };
            row.PointerPressed += (_, _) => { _picked = index; RefreshList(); };
            _list.Children.Add(row);
        }
        if (_items.Count == 0)
            _list.Children.Add(new TextBlock
            {
                Text = "Nothing planned yet. Add songs, readings, media and announcements on the right, in the order they happen. Headings help split the service into parts.",
                Classes = { "faint" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8),
            });
        _count.Text = _items.Count == 0 ? "" : $"{n} items · {_items.Count - n} headings";
    }

    private static Button Small(string icon, string tip, Action click)
    {
        var b = new Button { Classes = { "ghost", "small" }, Padding = new Thickness(6, 4), Content = new Icon { Kind = icon, Width = 12, Height = 12 } };
        ToolTip.SetTip(b, tip);
        b.Click += (_, e) => { e.Handled = true; click(); };
        return b;
    }

    private void Move(int i, int by)
    {
        var j = i + by;
        if (j < 0 || j >= _items.Count) return;
        (_items[i], _items[j]) = (_items[j], _items[i]);
        _picked = j;
        RefreshList();
    }

    private async Task SaveAsync()
    {
        var live = AppServices.Instance.Live;
        if (live.Client is not { } c) { _status.Text = "Not connected to the Live Output PC."; return; }
        var order = new ServiceOrder((_name.Text ?? "").Trim(), _items, _items.Any(i => i.Id == _current) ? _current : null).Clamped();
        await c.SendAsync(new SaveServiceOrder(order));
        Close();
    }

    // ---------------- Planning Center ----------------

    private void Ask(Message m, string status)
    {
        _pcoStatus.Text = status;
        if (AppServices.Instance.Live.Client is { } c) _ = c.SendAsync(m);
        else _pcoStatus.Text = "Not connected to the Live Output PC.";
    }

    private void AskPlans()
    {
        if (_pcoType.SelectedIndex < 0 || _pcoType.SelectedIndex >= _pcoTypes.Count) return;
        _pcoPlans = [];
        _pcoPlan.ItemsSource = null;
        Ask(new AskPlanningCenter("plans", _pcoTypes[_pcoType.SelectedIndex].Id), "Finding the coming plans…");
    }

    private void OnLive(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LiveModel.PlanningCenter) || AppServices.Instance.Live.PlanningCenter is not { } p) return;
        if (!p.Connected) { _pcoStatus.Text = "Planning Center is not connected. An admin can connect it in Settings › Lyrics & CCLI."; return; }
        if (p.Error is { } err) { _pcoStatus.Text = err; return; }
        if (p.Types is { } types)
        {
            _pcoTypes = types;
            _pcoType.ItemsSource = types.Select(t => t.Name).ToList();
            _pcoStatus.Text = types.Count == 0 ? "No service types in Planning Center." : "";
            if (types.Count > 0) _pcoType.SelectedIndex = 0;
        }
        if (p.Plans is { } plans)
        {
            _pcoPlans = plans;
            _pcoPlan.ItemsSource = plans.Select(x => x.Title.Length > 0 ? $"{x.Dates} · {x.Title}" : x.Dates).ToList();
            _pcoStatus.Text = plans.Count == 0 ? "No coming plans for this service type." : "";
            if (plans.Count > 0) _pcoPlan.SelectedIndex = 0;
        }
        if (p.Done is { } done)
        {
            var order = AppServices.Instance.Live.Service;
            _items.Clear();
            _items.AddRange(order.Items);
            _name.Text = order.Name;
            _current = order.CurrentId;
            _picked = -1;
            RefreshList();
            _pcoStatus.Text = done;
        }
    }

    private Task ImportPlanAsync()
    {
        if (_pcoType.SelectedIndex < 0 || _pcoType.SelectedIndex >= _pcoTypes.Count) { _pcoStatus.Text = "Pick a service type."; return Task.CompletedTask; }
        if (_pcoPlan.SelectedIndex < 0 || _pcoPlan.SelectedIndex >= _pcoPlans.Count) { _pcoStatus.Text = "Pick a plan."; return Task.CompletedTask; }
        var type = _pcoTypes[_pcoType.SelectedIndex];
        var plan = _pcoPlans[_pcoPlan.SelectedIndex];
        var name = $"{type.Name}, {plan.Dates}" + (plan.Title.Length > 0 ? $" · {plan.Title}" : "");
        Ask(new ImportPlan(type.Id, plan.Id, name), "Bringing the plan in…");
        return Task.CompletedTask;
    }

    private sealed record Choice(string Title, string Ref, string Sub)
    {
        public override string ToString() => Sub.Length > 0 ? $"{Title}  ·  {Sub}" : Title;
    }
}
