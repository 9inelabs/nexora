using System.Text.Json;
using Nexora.Audio.Mix;
using Nexora.Audio.Record;

namespace Nexora.Audio.Show;

/// <summary>What kind of outside file a project uses.</summary>
public enum AssetKind
{
    /// <summary>A multitrack recording (a folder of WAV files). Kept outside the project: too large to pack.</summary>
    Recording,
    /// <summary>A VST3 plugin used on a strip. Must be installed on the PC.</summary>
    Plugin,
    /// <summary>A drum trigger sample. Packed inside the project, and copied into the drum library on opening.</summary>
    Sample,
}

/// <summary>One outside file a project uses, and where it was when the project was saved.</summary>
/// <param name="Id">The recording's take id, the plugin's class id, or the sample's "Kit/Name.wav".</param>
/// <param name="UsedBy">Which strips use it ("Kick In, Snare"), for the message when it is missing.</param>
public sealed record AssetRef(AssetKind Kind, string Id, string Name, string Path, string UsedBy = "");

/// <summary>An outside file that cannot be found on this PC.</summary>
public sealed record MissingAsset(AssetRef Asset, string Problem);

/// <summary>
/// Finds the outside files a project uses (recordings, plugins, drum samples), checks they are on this PC,
/// collects recordings next to a project so it can move to another PC, and relinks recordings from a folder.
/// </summary>
public static class ProjectAssets
{
    private static readonly JsonSerializerOptions Json = new(MixState.Json) { WriteIndented = true };

    /// <summary>The recordings folder the recorder uses (its own setting, or the data folder's "recordings").</summary>
    public static string RecordingsFolder(string dataDir)
    {
        try
        {
            var f = Path.Combine(dataDir, "recorder.json");
            if (File.Exists(f) && JsonSerializer.Deserialize<TapeSettings>(File.ReadAllText(f), Json)?.Folder is { Length: > 0 } folder) return folder;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        return Path.Combine(dataDir, "recordings");
    }

    /// <summary>Everything outside the project that the desk's files use right now.</summary>
    public static IReadOnlyList<AssetRef> Find(string dataDir)
    {
        var list = new List<AssetRef>();
        MixState? mix = null;
        try
        {
            var mf = Path.Combine(dataDir, "mix.json");
            if (File.Exists(mf)) mix = MixState.FromJson(ReadShared(mf));
        }
        catch (Exception e) when (e is JsonException or IOException or NotSupportedException) { }
        if (mix is not null) list.AddRange(FromMix(mix));

        // Recordings: every take in the recordings folder (the project keeps their names and where they were).
        var rec = RecordingsFolder(dataDir);
        try
        {
            if (Directory.Exists(rec))
                foreach (var dir in Directory.EnumerateDirectories(rec))
                {
                    var t = LoadTake(dir);
                    if (t is null || t.Open) continue;
                    list.Add(new AssetRef(AssetKind.Recording, t.Id, t.Name, dir));
                }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return list;
    }

    /// <summary>Plugins and drum samples a mix uses.</summary>
    public static IEnumerable<AssetRef> FromMix(MixState mix)
    {
        var plugins = new Dictionary<string, (PluginRef P, List<string> Strips)>(StringComparer.OrdinalIgnoreCase);
        var samples = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in mix.AllStrips())
        {
            var who = MixState.Label(s);
            foreach (var r in s.Rack)
                if (r.Plugin is { } p)
                {
                    if (!plugins.TryGetValue(p.ClassId, out var e)) plugins[p.ClassId] = e = (p, []);
                    if (!e.Strips.Contains(who)) e.Strips.Add(who);
                }
            if (s.Kind == StripKind.Channel)
                foreach (var l in s.Trigger.Layers)
                    foreach (var smp in l.Samples)
                    {
                        if (!samples.TryGetValue(smp, out var ws)) samples[smp] = ws = [];
                        if (!ws.Contains(who)) ws.Add(who);
                    }
        }
        foreach (var (id, (p, strips)) in plugins)
            yield return new AssetRef(AssetKind.Plugin, id, string.IsNullOrEmpty(p.Vendor) ? p.Name : $"{p.Name} ({p.Vendor})", p.Path, string.Join(", ", strips));
        foreach (var (smp, strips) in samples)
            yield return new AssetRef(AssetKind.Sample, smp, System.IO.Path.GetFileNameWithoutExtension(smp), smp, string.Join(", ", strips));
    }

    /// <summary>The project's outside files that are not on this PC. Plugins are looked for where they were installed.</summary>
    public static IReadOnlyList<MissingAsset> Missing(string dataDir, IEnumerable<AssetRef> assets)
    {
        var missing = new List<MissingAsset>();
        var takes = TakeIds(RecordingsFolder(dataDir));
        var drums = Path.Combine(dataDir, "drums");
        foreach (var a in assets)
        {
            switch (a.Kind)
            {
                case AssetKind.Recording:
                    if (!takes.ContainsKey(a.Id)) missing.Add(new(a, $"The recording \"{a.Name}\" is not in this PC's recordings folder. It was in {a.Path}."));
                    else if (!TracksPresent(takes[a.Id])) missing.Add(new(a, $"Some of the files of the recording \"{a.Name}\" are missing."));
                    break;
                case AssetKind.Plugin:
                    if (!(File.Exists(a.Path) || Directory.Exists(a.Path)))
                        missing.Add(new(a, $"The plugin {a.Name} is not installed on this PC (used on {a.UsedBy}). Those strips pass the sound straight through until it is."));
                    break;
                case AssetKind.Sample:
                    var parts = a.Id.Replace('\\', '/').Split('/');
                    var isStarter = parts.Length > 0 && string.Equals(parts[0], Drums.DrumLibrary.StarterKit, StringComparison.OrdinalIgnoreCase);
                    if (!isStarter && !File.Exists(Path.Combine(drums, Path.Combine(parts))))
                        missing.Add(new(a, $"The drum sample \"{a.Id}\" is not in the drum library (used on {a.UsedBy}). Those triggers play the natural drum only."));
                    break;
            }
        }
        return missing;
    }

    /// <summary>
    /// Copies the project's recordings into a folder next to the project file ("Name recordings"), so the
    /// project and its recordings can be carried to another PC together. Returns how many were copied.
    /// </summary>
    public static int Collect(string dataDir, string projectFile, IEnumerable<AssetRef> assets, Action<string>? progress = null)
    {
        var target = CollectFolder(projectFile);
        var takes = TakeIds(RecordingsFolder(dataDir));
        var n = 0;
        foreach (var a in assets.Where(a => a.Kind == AssetKind.Recording))
        {
            if (!takes.TryGetValue(a.Id, out var dir)) continue;
            var take = LoadTake(dir);
            if (take is null) continue;
            var dst = Path.Combine(target, Path.GetFileName(dir));
            Directory.CreateDirectory(dst);
            // Imported takes point at files elsewhere: the copy carries the files themselves.
            var copy = JsonSerializer.Deserialize<Take>(JsonSerializer.Serialize(take, Json), Json)!;
            foreach (var tr in copy.Tracks)
            {
                var src = Path.IsPathRooted(tr.File) ? tr.File : Path.Combine(dir, tr.File);
                if (!File.Exists(src)) continue;
                var name = Path.GetFileName(src);
                progress?.Invoke($"Copying {a.Name}: {name}");
                var to = Path.Combine(dst, name);
                if (!File.Exists(to) || new FileInfo(to).Length != new FileInfo(src).Length) File.Copy(src, to, true);
                tr.File = name;
            }
            File.WriteAllText(Path.Combine(dst, "take.json"), JsonSerializer.Serialize(copy, Json));
            n++;
        }
        return n;
    }

    public static string CollectFolder(string projectFile) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(projectFile)) ?? ".", Path.GetFileNameWithoutExtension(projectFile) + " recordings");

    /// <summary>
    /// Looks in a folder (and the folders in it) for the project's missing recordings, by their take id, and
    /// copies each one found into this PC's recordings folder. Returns the names found.
    /// </summary>
    public static IReadOnlyList<string> Relink(string dataDir, string folder, IEnumerable<AssetRef> assets)
    {
        if (!Directory.Exists(folder)) throw new InvalidOperationException("That folder could not be found.");
        var rec = RecordingsFolder(dataDir);
        var here = TakeIds(rec);
        var wanted = assets.Where(a => a.Kind == AssetKind.Recording && !here.ContainsKey(a.Id)).ToDictionary(a => a.Id);
        var found = new List<string>();
        if (wanted.Count == 0) return found;
        var candidates = new List<string> { folder };
        try { candidates.AddRange(Directory.EnumerateDirectories(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true })); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        foreach (var dir in candidates)
        {
            var t = LoadTake(dir);
            if (t is null || !wanted.TryGetValue(t.Id, out var a)) continue;
            var dst = Path.Combine(rec, Path.GetFileName(dir));
            Directory.CreateDirectory(dst);
            foreach (var tr in t.Tracks)
            {
                var src = Path.IsPathRooted(tr.File) ? tr.File : Path.Combine(dir, tr.File);
                if (!File.Exists(src)) continue;
                var to = Path.Combine(dst, Path.GetFileName(src));
                if (!string.Equals(Path.GetFullPath(src), Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase)) File.Copy(src, to, true);
                tr.File = Path.GetFileName(src);
            }
            File.WriteAllText(Path.Combine(dst, "take.json"), JsonSerializer.Serialize(t, Json));
            found.Add(a.Name);
            wanted.Remove(t.Id);
            if (wanted.Count == 0) break;
        }
        return found;
    }

    private static Dictionary<string, string> TakeIds(string folder)
    {
        var d = new Dictionary<string, string>();
        try
        {
            if (Directory.Exists(folder))
                foreach (var dir in Directory.EnumerateDirectories(folder))
                    if (LoadTake(dir) is { } t) d.TryAdd(t.Id, dir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return d;
    }

    private static bool TracksPresent(string dir) =>
        LoadTake(dir) is { } t && t.Tracks.All(tr => File.Exists(Path.IsPathRooted(tr.File) ? tr.File : Path.Combine(dir, tr.File)));

    private static Take? LoadTake(string dir)
    {
        try
        {
            var f = Path.Combine(dir, "take.json");
            return File.Exists(f) ? JsonSerializer.Deserialize<Take>(File.ReadAllText(f), Json) : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    private static string ReadShared(string file)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(fs);
        return r.ReadToEnd();
    }
}
