using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.App.Controls;
using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.App.ViewModels;

/// <summary>
/// The service order in the top bar: where the service is now, what comes next, and one button to move on.
/// Moving on loads the item into the preview of the section that shows it, on every PC that runs that section.
/// </summary>
public sealed partial class ShellViewModel
{
    public ObservableCollection<ServiceRow> ServiceRows { get; } = [];
    [ObservableProperty] private string _serviceName = "";
    [ObservableProperty] private string _serviceNow = "";
    [ObservableProperty] private string _serviceNext = "";
    [ObservableProperty] private bool _hasService;

    /// <summary>Raised when the operator asks to plan the service (the view opens the editor).</summary>
    public event Action? EditServiceRequested;

    private string? _seenCurrent;
    private bool _goingHere;

    private void LoadService(bool first)
    {
        var order = Live.Service;
        ServiceName = order.Name;
        HasService = order.Items.Count > 0;
        ServiceRows.Clear();
        var n = 0;
        foreach (var item in order.Items)
        {
            if (item.Kind != ServiceItemKind.Heading) n++;
            ServiceRows.Add(new ServiceRow(item, item.Kind == ServiceItemKind.Heading ? 0 : n, item.Id == order.CurrentId, Available(item)));
        }
        ServiceNow = order.Current is { } c ? c.Title : HasService ? "Not started" : "No service order yet";
        ServiceNext = (order.CurrentId is null ? order.Items.FirstOrDefault(i => i.Kind != ServiceItemKind.Heading) : order.Next) is { } nx
            ? "Next: " + nx.Title : HasService ? "End of the service" : "";
        if (first) { _seenCurrent = order.CurrentId; return; }
        if (order.CurrentId == _seenCurrent) return;
        _seenCurrent = order.CurrentId;
        var here = _goingHere;
        _goingHere = false;
        if (order.Current is { } cur) LoadHere(cur, here);
    }

    /// <summary>True when this PC runs the section the item belongs to (so the button can say where it goes).</summary>
    private bool Available(ServiceItem item) => item.Section is { } k && _sections.Contains(k);

    private void LoadHere(ServiceItem item, bool select)
    {
        foreach (var p in Pages)
        {
            if (p.Page is not IServiceItemTarget t || !t.LoadServiceItem(item)) continue;
            // Only the PC that moved the service jumps to the page; the others just have it ready in their preview.
            if (select && Selected != p && Selected?.Page is not LiveOutputViewModel) Select(p);
            Live.RaiseToast($"Ready in {p.Title}: {item.Title}");
            return;
        }
    }

    [RelayCommand]
    private Task ServiceStep(string by)
    {
        var order = Live.Service;
        var target = order.CurrentId is null && by == "1" ? order.Items.FirstOrDefault(i => i.Kind != ServiceItemKind.Heading) : order.Step(by == "1" ? 1 : -1);
        return target is null ? Task.CompletedTask : GoTo(target.Id);
    }

    [RelayCommand]
    private Task GoToService(ServiceRow row) => row.Item.Kind == ServiceItemKind.Heading ? Task.CompletedTask : GoTo(row.Item.Id);

    [RelayCommand]
    private void EditService() => EditServiceRequested?.Invoke();

    private Task GoTo(string? id)
    {
        if (Live.Client is not { } c) return Task.CompletedTask;
        _goingHere = true;
        // The item may already be current (pressed again): load it here anyway.
        if (id == Live.Service.CurrentId && Live.Service.Current is { } cur) { _goingHere = false; LoadHere(cur, true); return Task.CompletedTask; }
        return c.SendAsync(new GoToServiceItem(id));
    }
}

public sealed class ServiceRow(ServiceItem item, int number, bool isCurrent, bool here)
{
    public ServiceItem Item => item;
    public string Number => number > 0 ? number.ToString() : "";
    public string Title => item.Title;
    public string Sub => item.Kind switch
    {
        ServiceItemKind.Heading => "",
        ServiceItemKind.Scripture => item.Ref ?? "",
        ServiceItemKind.Song => item.Arrangement is { Length: > 0 } a ? "Song · " + a : "Song",
        _ => ServiceItem.KindName(item.Kind),
    } + (item.Note is { Length: > 0 } n ? (item.Kind == ServiceItemKind.Heading ? "" : " · ") + n : "");
    public bool IsHeading => item.Kind == ServiceItemKind.Heading;
    public bool IsItem => !IsHeading;
    public bool IsCurrent => isCurrent;
    /// <summary>This PC runs the item's section, so it loads here.</summary>
    public bool Here => here;
    public string Icon => item.Section is { } k ? Icons.ForSection(k) : "lowerthirds";
}
