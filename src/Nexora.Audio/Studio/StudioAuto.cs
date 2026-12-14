using System.Globalization;

namespace Nexora.Audio.Studio;

/// <summary>Volume and pan automation: reading lanes, writing them, and keeping them with the clips when edited.</summary>
public static class StudioAuto
{
    /// <summary>The lane's value at a frame: held before the first point and after the last, a straight line between.</summary>
    public static double At(List<AutoPoint> lane, long frame, double fallback)
    {
        var n = lane.Count;
        if (n == 0) return fallback;
        if (frame <= lane[0].Frame) return lane[0].Value;
        if (frame >= lane[n - 1].Frame) return lane[n - 1].Value;
        // Binary search for the last point at or before the frame.
        int lo = 0, hi = n - 1;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) / 2;
            if (lane[mid].Frame <= frame) lo = mid;
            else hi = mid;
        }
        var a = lane[lo];
        var b = lane[hi];
        return b.Frame == a.Frame ? b.Value : a.Value + (b.Value - a.Value) * (frame - a.Frame) / (double)(b.Frame - a.Frame);
    }

    public static bool Uses(List<AutoPoint> lane, bool on) => on && lane.Count > 0;

    /// <summary>The track's level at a frame (its volume lane, else its level), with its folder's added.</summary>
    public static double GainDb(StudioSession s, StudioTrack t, long frame)
    {
        var db = Uses(t.Volume, t.VolumeOn) ? At(t.Volume, frame, t.GainDb) : t.GainDb;
        return Math.Max(StudioTrack.MinDb, db + FolderDb(s, t, frame));
    }

    public static double FolderDb(StudioSession s, StudioTrack t, long frame) =>
        s.Folder(t.Folder) is { } f ? Uses(f.Volume, f.VolumeOn) ? At(f.Volume, frame, f.GainDb) : f.GainDb : 0;

    public static double Pan(StudioTrack t, long frame) => Uses(t.PanAuto, t.PanOn) ? Math.Clamp(At(t.PanAuto, frame, t.Pan), -1, 1) : t.Pan;

    /// <summary>A lane read from a file put right: sorted, inside the limits, nothing broken.</summary>
    public static List<AutoPoint> Mend(List<AutoPoint>? lane, double min, double max)
    {
        var list = (lane ?? []).Where(p => p is not null && double.IsFinite(p.Value)).ToList();
        foreach (var p in list)
        {
            p.Frame = Math.Max(0, p.Frame);
            p.Value = Math.Clamp(p.Value, min, max);
        }
        list.Sort((a, b) => a.Frame.CompareTo(b.Frame));
        return list;
    }

    /// <summary>"seconds:value" pairs, comma-separated, as the screen sends them.</summary>
    public static List<AutoPoint> Parse(string? text, double rate, double min, double max)
    {
        var list = new List<AutoPoint>();
        foreach (var part in (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = part.Split(':');
            if (kv.Length != 2 || !double.TryParse(kv[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var sec) ||
                !double.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) continue;
            list.Add(new AutoPoint { Frame = (long)Math.Round(sec * rate), Value = v });
        }
        return Mend(list, min, max);
    }

    /// <summary>
    /// Writes a value while playing ("riding the fader"): the points between the last one this pass wrote and now
    /// are replaced by one at now. <paramref name="since"/> is that last frame (or -1 at the start of a pass).
    /// </summary>
    public static void Write(List<AutoPoint> lane, long since, long now, double value)
    {
        if (since >= 0 && since <= now) lane.RemoveAll(p => p.Frame > since && p.Frame <= now);
        else lane.RemoveAll(p => p.Frame == now);
        lane.Add(new AutoPoint { Frame = now, Value = value });
        lane.Sort((a, b) => a.Frame.CompareTo(b.Frame));
    }

    /// <summary>Moves the points in [from, to) on a track by <paramref name="delta"/> (with clips that moved), covering what they land on.</summary>
    public static void Shift(StudioTrack t, long from, long to, long delta)
    {
        if (delta == 0) return;
        foreach (var lane in new[] { t.Volume, t.PanAuto })
        {
            var moving = lane.Where(p => p.Frame >= from && p.Frame < to).ToList();
            if (moving.Count == 0) continue;
            lane.RemoveAll(moving.Contains);
            lane.RemoveAll(p => p.Frame >= from + delta && p.Frame < to + delta);
            foreach (var p in moving) p.Frame = Math.Max(0, p.Frame + delta);
            lane.AddRange(moving);
            lane.Sort((a, b) => a.Frame.CompareTo(b.Frame));
        }
    }

    /// <summary>A stretch was taken out and the gap closed: its points go, and the later ones move up.</summary>
    public static void CloseGap(List<AutoPoint> lane, long from, long to)
    {
        lane.RemoveAll(p => p.Frame >= from && p.Frame < to);
        foreach (var p in lane.Where(p => p.Frame >= to)) p.Frame -= to - from;
    }
}
