using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.App.Controls;
using Nexora.App.Services;
using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.App.ViewModels;

/// <summary>The working frame after sign-in: side rail with the open sections, Live Output and Settings.</summary>
public sealed partial class ShellViewModel : ViewModelBase
{
    private readonly MainViewModel _main;
    private readonly IReadOnlyList<SectionKind> _sections;

    public ShellViewModel(MainViewModel main, IReadOnlyList<SectionKind> sections, bool liveOutput, bool settings)
    {
        _main = main;
        _sections = sections;
        // NEX-Audio is its own app now; a day that still lists it simply leaves it out here.
        foreach (var k in sections.Where(k => k != SectionKind.Audio))
            Pages.Add(new RailItem(Icons.ForSection(k), Sections.Get(k).Title,
                PageFor(k)));
        if (liveOutput || (sections.Count == 0 && !settings && Live.User?.MayRunLiveOutput == true))
            Pages.Insert(0, new RailItem("live", "Live Output", new LiveOutputViewModel()));
        if (Live.User?.IsAdmin == true)
            SettingsItem = new RailItem("settings", "Settings", null);

        if (Live.Client is { } c && sections.Count > 0) _ = c.OpenSectionsAsync(sections);
        else if (Live.Client is { } c2) _ = c2.OpenSectionsAsync([]);

        Live.PropertyChanged += OnLive;
        LoadService(first: true);
        MidiIn.Instance.Pressed += OnMidi;
        MidiIn.Instance.Start();
        if (settings && SettingsItem is not null) Select(SettingsItem);
        else if (Pages.Count > 0) Select(Pages[0]);
        else if (SettingsItem is not null) Select(SettingsItem);
    }

    private static ViewModelBase PageFor(SectionKind k) => k switch
    {
        SectionKind.Scripture => new ScriptureSectionViewModel(),
        SectionKind.Lyrics => new LyricsSectionViewModel(),
        SectionKind.Announcements => new AnnouncementsSectionViewModel(),
        SectionKind.LowerThirds => new LowerThirdsSectionViewModel(),
        SectionKind.Countdown => new CountdownSectionViewModel(),
        SectionKind.MinisterTimer => new MinisterTimerSectionViewModel(),
        SectionKind.Camera => new CameraSectionViewModel(),
        SectionKind.Media => new MediaSectionViewModel(),
        SectionKind.Presentations => new PresentationsSectionViewModel(),
        _ => new TestSlideSectionViewModel(k),
    };

    public ObservableCollection<RailItem> Pages { get; } = [];
    public RailItem? SettingsItem { get; }
    public bool HasSettings => SettingsItem is not null;

    [ObservableProperty] private RailItem? _selected;
    [ObservableProperty] private ViewModelBase? _page;

    public string Title => Selected?.Title ?? "";
    public string Subtitle => Page switch
    {
        LiveOutputViewModel => $"{S.Config.PcName} · {(S.IsLiveOutputPc ? "server" : "remote control")}",
        SettingsViewModel => "Admin",
        _ => $"{Live.User?.Name} · {S.Config.PcName}",
    };

    public string UserName => Live.User?.Name ?? "";
    public string UserInitials => Live.User?.Initials ?? "";
    public string LinkText => Live.LinkText;
    public bool LinkOk => Live.IsConnected;
    public bool LinkLost => !Live.IsConnected;
    public bool VersionMismatch => Live.VersionMismatch;
    public string VersionText => $"This PC runs NEXORA {Nexora.App.Services.AppServices.Version}, the Live Output PC runs {Live.ServerVersion}. Install the same version on every PC before going live.";

    [RelayCommand]
    private void Select(RailItem item)
    {
        if (item == SettingsItem && item.Page is null)
            item.Page = new SettingsViewModel(_main);
        foreach (var p in Pages) p.IsSelected = p == item;
        if (SettingsItem is not null) SettingsItem.IsSelected = SettingsItem == item;
        Selected = item;
        Page = item.Page;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Subtitle));
    }

    [RelayCommand]
    private void AddSections() => _main.GoSectionPicker(_sections);

    [RelayCommand]
    private Task SignOut() => _main.SignOutAsync();

    /// <summary>Keyboard: Ctrl+1..9 switch pages, everything else goes to the current page.</summary>
    public bool HandleKey(Key key, KeyModifiers mods)
    {
        if (mods.HasFlag(KeyModifiers.Control) && key is >= Key.D1 and <= Key.D9)
        {
            var i = key - Key.D1;
            if (i < Pages.Count) Select(Pages[i]);
            return true;
        }
        if (mods == KeyModifiers.Control && key is Key.PageDown or Key.PageUp)
        {
            _ = ServiceStep(key == Key.PageDown ? "1" : "-1");
            return true;
        }
        if (key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt)
            && Shortcuts.Instance.ActionFor(new KeyGesture(key, mods).ToString()) is { } action)
        {
            _ = RunShortcut(action);
            return true;
        }
        return Page is IKeyHandler h && h.HandleKey(key, mods);
    }

    private void OnLive(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Live.LinkText) or nameof(Live.IsConnected))
        {
            OnPropertyChanged(nameof(LinkText));
            OnPropertyChanged(nameof(LinkOk));
            OnPropertyChanged(nameof(LinkLost));
        }
        if (e.PropertyName == nameof(Live.Library)) LoadService(first: false);
        if (e.PropertyName == nameof(Live.VersionMismatch))
        {
            OnPropertyChanged(nameof(VersionMismatch));
            OnPropertyChanged(nameof(VersionText));
        }
    }

    /// <summary>Runs what a key or MIDI pad is set to do. The Live Output PC checks the rights, as for a button.</summary>
    public Task RunShortcut(string action)
    {
        if (Live.Client is not { } c) return Task.CompletedTask;
        if (action.StartsWith(ShortcutActions.MacroPrefix, StringComparison.Ordinal))
            return c.SendAsync(new RunMacro(action[ShortcutActions.MacroPrefix.Length..]));
        if (action == ShortcutActions.ServiceNext) return ServiceStep("1");
        if (action == ShortcutActions.ServiceBack) return ServiceStep("-1");
        if (action.StartsWith(ShortcutActions.ScreenPrefix, StringComparison.Ordinal)
            && Enum.TryParse<ScreenAction>(action[ShortcutActions.ScreenPrefix.Length..], out var a))
            return Task.WhenAll(Live.Snapshot.Screens.Select(s => c.SendAsync(new ScreenCommand(s.Id, a))));
        return Task.CompletedTask;
    }

    private void OnMidi(MidiEvent e)
    {
        if (Live.MidiTriggers.FirstOrDefault(t => t.Matches(e.Channel, e.Number, e.Controller)) is { } t && Live.Client is { } c)
            _ = c.SendAsync(new RunMacro(t.MacroId));
    }

    public override void OnLeave()
    {
        MidiIn.Instance.Pressed -= OnMidi;
        MidiIn.Instance.Stop();
        Live.PropertyChanged -= OnLive;
        foreach (var p in Pages) p.Page?.OnLeave();
        SettingsItem?.Page?.OnLeave();
    }
}

public sealed partial class RailItem(string icon, string title, ViewModelBase? page) : ObservableObject
{
    public string Icon => icon;
    public string Title => title;
    public ViewModelBase? Page { get; set; } = page;
    [ObservableProperty] private bool _isSelected;
}
