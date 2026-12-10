using Nexora.Core.Model;

namespace Nexora.App.ViewModels;

/// <summary>Transitions and animations: the Animate tab.</summary>
public sealed partial class PresentationsSectionViewModel
{
    /// <summary>The build picked in the Animate tab (its path end shows on the canvas).</summary>
    public int PickedBuild { get; private set; } = -1;

    public IReadOnlyList<SlideBuild> Builds => Slide?.Builds ?? [];

    /// <summary>Asks the view to play the slide in the editor, as the screens will.</summary>
    public event Action? PreviewRequested;

    public void Preview() => PreviewRequested?.Invoke();

    public void SetTransition(SlideTransition t, string? key = null) => EditSlide(s => s with { Transition = t.Clamped() }, key);

    /// <summary>The same transition on every slide.</summary>
    public void TransitionForAll()
    {
        if (Slide is not { } s) return;
        var t = s.Arrival;
        Edit(d => d with { Slides = d.Slides.Select(x => x with { Transition = t }).ToList() });
    }

    /// <summary>Adds an animation to each selected object (the first on a click, the rest with it).</summary>
    public void AddBuild(BuildType type, BuildEffect? effect = null)
    {
        if (Slide is null || Selected.Count == 0) return;
        var fx = effect ?? SlideMotion.EffectsFor(type)[0];
        var order = Slide.Objects.Where(o => Selected.Contains(o.Id)).Select(o => o.Id).ToList();
        var added = order.Select((id, i) => new SlideBuild(id, type, fx, i == 0 ? BuildStart.OnClick : BuildStart.WithPrevious,
            Path: type == BuildType.Path ? SlideMotion.LinePath(0.2, 0) : null)).ToList();
        EditSlide(s => s with { Builds = (s.Builds ?? []).Concat(added).ToList() });
        PickedBuild = Builds.Count - added.Count;
        SelectionChanged?.Invoke();
    }

    public void EditBuild(int index, Func<SlideBuild, SlideBuild> change, string? key = null)
    {
        if (index < 0 || index >= Builds.Count) return;
        EditSlide(s => s with { Builds = (s.Builds ?? []).Select((b, i) => i == index ? change(b).Clamped() : b).ToList() }, key);
    }

    public void RemoveBuild(int index)
    {
        if (index < 0 || index >= Builds.Count) return;
        EditSlide(s => s with { Builds = (s.Builds ?? []).Where((_, i) => i != index).ToList() });
        PickedBuild = Math.Min(PickedBuild, Builds.Count - 1);
        SelectionChanged?.Invoke();
    }

    public void MoveBuild(int index, int by)
    {
        var to = index + by;
        if (index < 0 || index >= Builds.Count || to < 0 || to >= Builds.Count) return;
        EditSlide(s =>
        {
            var list = (s.Builds ?? []).ToList();
            (list[index], list[to]) = (list[to], list[index]);
            return s with { Builds = list };
        });
        PickedBuild = to;
        SelectionChanged?.Invoke();
    }

    public void PickBuild(int index)
    {
        PickedBuild = index;
        if (index >= 0 && index < Builds.Count)
        {
            Selected.Clear();
            Selected.Add(Builds[index].ObjectId);
        }
        SelectionChanged?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>Drags the end of the picked motion path (in parts of the slide, from where the object starts).</summary>
    public void MovePathEnd(double dx, double dy) =>
        EditBuild(PickedBuild, b => b.Type == BuildType.Path ? b with { Path = SlideMotion.EndAt(b.Path ?? SlideMotion.LinePath(0.2, 0), dx, dy) } : b, "path");

    /// <summary>The click number each object's first animation plays on (shown as small tags on the canvas).</summary>
    public IReadOnlyDictionary<string, string> BuildTags()
    {
        if (Slide is not { } s) return new Dictionary<string, string>();
        var tags = new Dictionary<string, List<int>>();
        foreach (var t in SlideMotion.Plan(s))
        {
            if (!tags.TryGetValue(t.Build.ObjectId, out var l)) tags[t.Build.ObjectId] = l = [];
            if (!l.Contains(t.Step)) l.Add(t.Step);
        }
        return tags.ToDictionary(k => k.Key, k => string.Join(",", k.Value.Select(n => n == 0 ? "auto" : n.ToString())));
    }
}
