using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.App.Services;
using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.App.ViewModels;

/// <summary>Macros on the Live Output page: run buttons, the editor, and MIDI pads tied to them.</summary>
public sealed partial class LiveOutputViewModel
{
    public ObservableCollection<MacroChip> MacroChips { get; } = [];
    public ObservableCollection<MidiRow> MidiRows { get; } = [];

    /// <summary>Asks the view to open the macro editor (a window needs its owner).</summary>
    public event Action<Macro>? EditMacroRequested;

    [ObservableProperty] private MacroChip? _learningFor;
    [ObservableProperty] private string _midiText = "";

    public bool HasMacros => MacroChips.Count > 0;
    public bool NoMacros => MacroChips.Count == 0;
    public bool HasMidiRows => MidiRows.Count > 0;
    public bool IsLearning => LearningFor is not null;
    public string LearnText => LearningFor is { } m ? $"Press a pad or key on your MIDI device for “{m.Name}”…" : "";

    partial void OnLearningForChanged(MacroChip? value)
    {
        OnPropertyChanged(nameof(IsLearning));
        OnPropertyChanged(nameof(LearnText));
    }

    private void LoadMacros()
    {
        MacroChips.Clear();
        foreach (var m in Live.Macros) MacroChips.Add(new MacroChip(m));
        MidiRows.Clear();
        foreach (var t in Live.MidiTriggers)
            MidiRows.Add(new MidiRow(t, Live.Macros.FirstOrDefault(m => m.Id == t.MacroId)?.Name ?? "(deleted macro)"));
        var devices = MidiIn.Instance.Devices;
        MidiText = !OperatingSystem.IsWindows() ? "MIDI pads work on Windows."
            : devices.Count == 0 ? "No MIDI device on this PC. Plug one in, then press Look again."
            : "MIDI on this PC: " + string.Join(", ", devices);
        OnPropertyChanged(nameof(HasMacros));
        OnPropertyChanged(nameof(NoMacros));
        OnPropertyChanged(nameof(HasMidiRows));
    }

    [RelayCommand]
    private Task RunMacroNow(MacroChip chip) => Live.Client is { } c ? c.SendAsync(new RunMacro(chip.Macro.Id)) : Task.CompletedTask;

    [RelayCommand]
    private void NewMacro() => EditMacroRequested?.Invoke(new Macro("", $"Macro {Live.Macros.Count + 1}", []));

    [RelayCommand]
    private void EditMacro(MacroChip chip) => EditMacroRequested?.Invoke(chip.Macro);

    /// <summary>Saves what the editor returned (or removes the macro and its MIDI pads).</summary>
    public async Task SaveMacroAsync(Macro? macro, string? deleteId)
    {
        if (Live.Client is not { } c) return;
        var list = Live.Macros.ToList();
        if (deleteId is { Length: > 0 })
        {
            list.RemoveAll(m => m.Id == deleteId);
            await c.SendAsync(new SaveMacros(list));
            if (Live.MidiTriggers.Any(t => t.MacroId == deleteId))
                await c.SendAsync(new SaveMidiTriggers(Live.MidiTriggers.Where(t => t.MacroId != deleteId).ToList()));
            return;
        }
        if (macro is null) return;
        var i = list.FindIndex(m => m.Id == macro.Id);
        if (i >= 0) list[i] = macro;
        else if (list.Count < Macro.MaxMacros) list.Add(macro);
        await c.SendAsync(new SaveMacros(list));
    }

    [RelayCommand]
    private void LearnMidi(MacroChip chip)
    {
        if (LearningFor == chip)
        {
            LearningFor = null;
            MidiIn.Instance.Learn(null);
            return;
        }
        MidiIn.Instance.Start();
        LearningFor = chip;
        MidiIn.Instance.Learn(e =>
        {
            LearningFor = null;
            if (Live.Client is not { } c) return;
            var list = Live.MidiTriggers.Where(t => !(t.Number == e.Number && t.Controller == e.Controller && (t.Channel == 0 || t.Channel == e.Channel))).ToList();
            list.Add(new MidiTrigger(Guid.NewGuid().ToString("N")[..10], e.Channel, e.Number, e.Controller, chip.Macro.Id));
            _ = c.SendAsync(new SaveMidiTriggers(list));
        });
    }

    [RelayCommand]
    private Task RemoveMidi(MidiRow row) =>
        Live.Client is { } c ? c.SendAsync(new SaveMidiTriggers(Live.MidiTriggers.Where(t => t.Id != row.Trigger.Id).ToList())) : Task.CompletedTask;

    [RelayCommand]
    private void RefreshMidi()
    {
        MidiIn.Instance.Start();
        LoadMacros();
    }
}

public sealed class MacroChip(Macro macro)
{
    public Macro Macro => macro;
    public string Name => macro.Name;
    public IBrush Colour { get; } = new SolidColorBrush(Color.TryParse(macro.Colour, out var c) ? c : Color.Parse("#E9C77E"));
    public IBrush Tint { get; } = new SolidColorBrush(Color.TryParse(macro.Colour, out var c) ? Color.FromArgb(0x22, c.R, c.G, c.B) : Color.Parse("#22E9C77E"));
    public string StepsText => macro.Steps.Count == 1 ? "1 step" : $"{macro.Steps.Count} steps";
}

public sealed class MidiRow(MidiTrigger trigger, string macroName)
{
    public MidiTrigger Trigger => trigger;
    public string Text => trigger.Text;
    public string MacroName => macroName;
}
