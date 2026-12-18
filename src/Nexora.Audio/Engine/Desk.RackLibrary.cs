using Nexora.Audio.Mix;
using Nexora.Audio.Plugins;

namespace Nexora.Audio.Engine;

/// <summary>Expected slot identities protect a reviewed edit from a concurrent reorder or recall.</summary>
public sealed record RackLibraryEdit(string StripId, string[] Expected, string Action, string? Slot = null,
    string? Type = null, string? Style = null, string? Path = null, string? ClassId = null,
    string? Preset = null, string? Name = null);

public sealed partial class Desk
{
    public async Task EditRackAsync(RackLibraryEdit edit)
    {
        Strip Target(MixState mix)
        {
            if (mix.Find(edit.StripId) is not { LiveInput: not null } target || edit.Expected == null ||
                !target.Rack.Select(r => r.Id).SequenceEqual(edit.Expected))
                throw new InvalidOperationException("The rack changed. Check the chain and try again.");
            return target;
        }

        int index = Array.IndexOf(edit.Expected ?? [], edit.Slot);
        bool single = edit.Action is "duplicate" or "saveInsert" or "replace" or "compare";
        if (single && index < 0) throw new InvalidOperationException("Select an occupied insert first.");
        if (edit.Action is "saveInsert" or "saveChain" or "duplicate" or "replace" or "recall" or "compare")
        {
            // Ask the worker outside the desk lock. Retain its state for undo as well as the preset.
            List<RackItem> sources;
            lock (_gate)
            {
                var rack = Target(_mix).Rack;
                sources = single ? [rack[index]] : [.. rack];
            }
            foreach (var item in sources)
            {
                if (item.Plugin == null || _engine?.ProcessorOf(item.Id) is not PluginProcessor worker) continue;
                var (component, controller) = await worker.GetStateAsync(TimeSpan.FromSeconds(2), requireReply: true);
                lock (_gate)
                {
                    var current = Target(_mix).Rack.First(r => r.Id == item.Id);
                    if (current.Plugin != null)
                        current.Plugin = current.Plugin with { State = component, ControllerState = controller };
                }
            }
        }

        if (edit.Action is "saveInsert" or "saveChain")
        {
            if (string.IsNullOrWhiteSpace(edit.Name) || edit.Name.Length > 40)
                throw new InvalidOperationException("Enter a preset name of up to 40 characters.");
            Strip source;
            lock (_gate) source = Target(_mix).Clone();
            if (source.Rack.Count == 0) throw new InvalidOperationException("Add an insert before saving.");
            if (single) source.Rack = [source.Rack[index]];
            _presets.Save(edit.Name, source, single ? "Rack inserts" : "Rack chains", insertsOnly: true);
            Edited();
            Changed?.Invoke();
            return;
        }

        if (edit.Action == "compare")
        {
            Change(mix =>
            {
                var item = Target(mix).Rack[index];
                var previous = item.Alternate;
                item.Alternate = new(new(item.Params), new(item.Text), item.Plugin?.State,
                    item.Plugin?.ControllerState, previous?.PlayingB != true);
                if (previous == null) return true;
                item.Params = new(previous.Params);
                item.Text = new(previous.Text);
                if (item.Plugin is { } plugin)
                {
                    // VST3 state loads at instance creation. Keep bypass, placement and routing intact.
                    item.Id = Guid.NewGuid().ToString("N")[..8];
                    item.Plugin = plugin with { State = previous.Component, ControllerState = previous.Controller };
                }
                return true;
            }, "compare insert settings");
            return;
        }

        var preset = edit.Preset is { Length: > 0 } id ? _presets.Load(id) ??
            throw new InvalidOperationException("That preset is no longer available.") : null;
        Change(mix =>
        {
            var target = Target(mix);
            var next = target.Rack.ToList();
            List<RackItem> incoming;
            if (edit.Action == "duplicate") incoming = [target.Rack[index].Clone()];
            else if (preset != null) incoming = preset.Sound.Rack.Select(r => r.Clone()).ToList();
            else if (edit.Type == "plugin")
            {
                var info = ResolvePlugin(edit.Path, edit.ClassId);
                incoming = [new RackItem { Type = "plugin", Plugin = new(info.Path, info.ClassId, info.Name, info.Vendor) }];
            }
            else if (edit.Type != null && Effects.Get(edit.Type) != null) incoming = [Effects.Default(edit.Type, edit.Style)];
            else throw new InvalidOperationException("Select an effect or preset.");

            if (incoming.Count == 0) throw new InvalidOperationException("This preset has no inserts.");
            int at = next.Count;
            switch (edit.Action)
            {
                case "append": break;
                case "duplicate": at = index + 1; break;
                case "replace" when incoming.Count == 1:
                    at = index;
                    incoming[0].Pre = next[index].Pre;
                    incoming[0].Bypass = next[index].Bypass;
                    next.RemoveAt(index);
                    break;
                case "recall" when preset != null: next.Clear(); at = 0; break;
                default: throw new InvalidOperationException("Choose a valid insert action.");
            }
            if (next.Count + incoming.Count > 8) throw new InvalidOperationException("This would exceed eight inserts.");
            foreach (var item in incoming)
            {
                if (item.Type == "plugin" && item.Plugin is { } plugin)
                {
                    var info = ResolvePlugin(plugin.Path, plugin.ClassId);
                    item.Plugin = plugin with { Path = info.Path, Name = info.Name, Vendor = info.Vendor };
                }
                else if (Effects.Get(item.Type) == null || item.Plugin != null)
                    throw new InvalidOperationException("The preset contains an unavailable effect.");
                item.Id = Guid.NewGuid().ToString("N")[..8];
            }
            next.InsertRange(at, incoming);
            // Validate the complete replacement before changing any live slot.
            var usage = Effects.Usage(mix);
            foreach (var item in target.Rack) usage[Effects.PoolOf(item.Type)] -= Effects.SlotsFor(item.Type, target.Stereo);
            foreach (var item in next)
            {
                var pool = Effects.PoolOf(item.Type);
                usage[pool] += Effects.SlotsFor(item.Type, target.Stereo);
                var limit = Effects.LimitOf(pool);
                if (limit > 0 && usage[pool] > limit)
                    throw new InvalidOperationException($"Not enough processing slots for {Effects.NameOf(item)}.");
            }
            target.Rack = next;
            return true;
        }, "edit rack inserts");
    }

    private PluginInfo ResolvePlugin(string? path, string? classId)
    {
        var candidates = Plugins.Where(p => !p.IsInstrument && !string.IsNullOrWhiteSpace(classId)
            && string.Equals(p.ClassId, classId, StringComparison.OrdinalIgnoreCase)).ToArray();
        return candidates.FirstOrDefault(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase))
            ?? (candidates.Length == 1 ? candidates[0] : throw new InvalidOperationException(
                "A VST3 effect is missing or ambiguous. Rescan the plug-ins and check the installation."));
    }
}
