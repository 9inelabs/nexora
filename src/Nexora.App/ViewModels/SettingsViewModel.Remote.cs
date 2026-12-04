using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.App.Services;
using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.App.ViewModels;

/// <summary>Settings › Network: the phone and tablet remote, and trigger links for Companion or Stream Deck.</summary>
public sealed partial class SettingsViewModel
{
    [ObservableProperty] private bool _remoteEnabled = true;
    [ObservableProperty] private string _remoteAddress = "";
    [ObservableProperty] private string _triggerKey = "";
    [ObservableProperty] private string _triggerExamples = "";
    [ObservableProperty] private string _remoteMessage = "";
    private bool _loadingRemote;

    public bool HasRemote => Live.Remote is not null;

    private void LoadRemote()
    {
        _loadingRemote = true;
        var r = Live.Remote ?? RemoteSettings.Default;
        RemoteEnabled = r.Enabled;
        TriggerKey = r.TriggerKey;
        var host = Live.Client?.CurrentUrl is { } u && !IPAddress.TryParse(u.Host, out var ip) ? u.Host
            : Live.Client?.CurrentUrl is { } u2 && IPAddress.TryParse(u2.Host, out var ip2) && !IPAddress.IsLoopback(ip2) ? u2.Host
            : Firewall.LanAddresses().FirstOrDefault() ?? "this-pc";
        var port = Live.RemotePort > 0 ? Live.RemotePort : Live.Client?.CurrentUrl?.Port ?? 0;
        var root = $"http://{host}:{port}";
        RemoteAddress = r.Enabled ? root + "/remote" : "The remote is off.";
        var macro = Live.Macros.FirstOrDefault()?.Name ?? "Sermon";
        TriggerExamples = r.Enabled && r.TriggerKey.Length > 0
            ? string.Join("\n",
                $"{root}/api/trigger/{r.TriggerKey}/macro/{Uri.EscapeDataString(macro)}",
                $"{root}/api/trigger/{r.TriggerKey}/next",
                $"{root}/api/trigger/{r.TriggerKey}/previous",
                $"{root}/api/trigger/{r.TriggerKey}/clear",
                $"{root}/api/trigger/{r.TriggerKey}/logo",
                $"{root}/api/trigger/{r.TriggerKey}/black")
            : "";
        OnPropertyChanged(nameof(HasRemote));
        _loadingRemote = false;
    }

    partial void OnRemoteEnabledChanged(bool value)
    {
        if (_loadingRemote || Live.Client is not { } c) return;
        _ = c.SendAsync(new SaveRemoteSettings((Live.Remote ?? RemoteSettings.Default) with { Enabled = value }));
        RemoteMessage = value ? "The remote is on." : "The remote is off. Phones and triggers get nothing.";
    }

    [RelayCommand]
    private async Task NewTriggerKey()
    {
        if (Live.Client is not { } c) return;
        // An empty key makes the Live Output PC choose a new one; the old links stop working at once.
        await c.SendAsync(new SaveRemoteSettings((Live.Remote ?? RemoteSettings.Default) with { TriggerKey = "" }));
        RemoteMessage = "New key made. Update the links in Companion or Stream Deck.";
    }

    [RelayCommand]
    private async Task CopyRemote(string what)
    {
        var text = what == "triggers" ? TriggerExamples : RemoteAddress;
        if (Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow.Clipboard: { } cb })
        {
            await cb.SetTextAsync(text);
            RemoteMessage = "Copied.";
        }
    }
}
