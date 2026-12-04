using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.Core.Protocol;

namespace Nexora.App.ViewModels;

/// <summary>Settings › Lyrics &amp; CCLI: the Planning Center sign-in (kept on the Live Output PC).</summary>
public sealed partial class SettingsViewModel
{
    [ObservableProperty] private string _pcoAppId = "";
    [ObservableProperty] private string _pcoSecret = "";
    [ObservableProperty] private string _pcoStatus = "Not connected.";
    [ObservableProperty] private bool _pcoConnected;

    private void ShowPlanningCenter(PlanningCenterInfo? p)
    {
        PcoConnected = p?.Connected == true;
        PcoStatus = p switch
        {
            null => "Checking…",
            { Connected: false } => "Not connected.",
            { Error: { } e } => e,
            { Types: { } t } => $"Connected ({p.Hint}). {t.Count} service type(s): {string.Join(", ", t.Take(4).Select(x => x.Name))}{(t.Count > 4 ? "…" : "")}",
            _ => $"Connected ({p.Hint}).",
        };
    }

    [RelayCommand]
    private async Task ConnectPlanningCenter()
    {
        if (Live.Client is not { } c) return;
        if (PcoAppId.Trim().Length == 0 || PcoSecret.Trim().Length == 0) { PcoStatus = "Enter both the application ID and the secret."; return; }
        PcoStatus = "Checking with Planning Center…";
        await c.SendAsync(new SavePlanningCenter(PcoAppId.Trim(), PcoSecret.Trim()));
        PcoSecret = "";
    }

    [RelayCommand]
    private async Task DisconnectPlanningCenter()
    {
        if (Live.Client is not { } c) return;
        await c.SendAsync(new SavePlanningCenter("", ""));
        PcoAppId = "";
        PcoSecret = "";
    }
}
