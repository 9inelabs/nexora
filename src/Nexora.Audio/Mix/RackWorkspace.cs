namespace Nexora.Audio.Mix;

/// <summary>Display order is independent of the graph order and of USB channel numbers.</summary>
public sealed record RackLayout(int Position = 0, string Folder = "", bool Favourite = false, int Key = 0,
    string Role = "", int? X = null, int? Y = null);
public sealed record RackComparison(EqSettings Eq, CompSettings Comp, GateSettings Gate, bool PlayingB)
{
    public RackComparison Copy() => new(Eq.Clone(), Comp.Clone(), Gate.Clone(), PlayingB);
}

public sealed record WorkspaceEdit(string Action, string[] Ids, string Value = "")
{
    public static IEnumerable<Strip> Ordered(MixState mix) =>
        LiveRack.Racks(mix).OrderBy(r => r.Layout is { Position: > 0 } l ? l.Position : int.MaxValue);

    public bool Apply(MixState mix)
    {
        var all = Ordered(mix).ToList();
        if (Ids == null || Ids.Length == 0 || Value == null) return false;
        var selected = all.Where(r => Ids.Contains(r.Id)).ToList();
        if (selected.Count != Ids.Length) return false;
        var first = selected[0];
        switch (Action)
        {
            case "order":
                var destination = all.FindIndex(r => r.Id == Value);
                if (destination < 0 || Ids.Contains(Value)) return false;
                var after = all.IndexOf(first) < destination;
                all.RemoveAll(selected.Contains);
                all.InsertRange(all.FindIndex(r => r.Id == Value) + (after ? 1 : 0), selected);
                for (var i = 0; i < all.Count; i++)
                    all[i].Layout = (all[i].Layout ?? new RackLayout()) with { Position = i + 1 };
                return true;
            case "folder" when Value.Length <= 40:
                foreach (var s in selected) s.Layout = (s.Layout ?? new RackLayout()) with { Folder = Value.Trim() };
                return true;
            case "favourite":
                foreach (var s in selected) s.Layout = (s.Layout ?? new RackLayout()) with { Favourite = Value == "on" };
                return true;
            case "key" when selected.Count == 1 && int.TryParse(Value, out int key) && key is >= 0 and <= 8:
                foreach (var s in all.Where(s => key > 0 && s.Layout?.Key == key))
                    s.Layout = s.Layout! with { Key = 0 };
                first.Layout = (first.Layout ?? new RackLayout()) with { Key = key };
                return true;
            case "colour" when Value.Length == 7 && Value[0] == '#' && Value.Skip(1).All(Uri.IsHexDigit):
                foreach (var s in selected) s.Colour = Value;
                return true;
            case "icon" when Value == "" || ChannelIcons.Find(Value) != null:
                foreach (var s in selected) s.Icon = Value;
                return true;
            case "compare" when selected.Count == 1:
                // Compare native tone and dynamics only. Never reload a plug-in or repatch a return.
                var other = first.Comparison;
                first.Comparison = new(first.Eq.Clone(), first.Comp.Clone(), first.Gate.Clone(), other?.PlayingB != true);
                if (other != null)
                {
                    first.Eq = other.Eq.Clone();
                    first.Comp = other.Comp.Clone();
                    first.Gate = other.Gate.Clone();
                }
                return true;
            default: return false;
        }
    }
}
