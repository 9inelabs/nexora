using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Nexora.Audio.Mix;

namespace Nexora.Audio.Show;

/// <summary>What a project (or older show) file says about itself.</summary>
public sealed record ShowManifest(string Format, int Version, string Name, DateTime SavedUtc, string SavedBy, string App)
{
    /// <summary>NEX-Audio projects (.nexa), version 2 on.</summary>
    public const string FormatName = "nexaudio-project";
    /// <summary>Show files (.nexshow) from before projects: version 1, still opened.</summary>
    public const string OldFormatName = "nexaudio-show";
    public const int CurrentVersion = 2;
    /// <summary>The NEX-Audio version that saved it, for the "saved by a newer NEX-Audio" message.</summary>
    public string? AppVersion { get; init; }
}

/// <summary>What is inside a show file, once checked.</summary>
/// <param name="Samples">Drum trigger samples carried in the show (the starter kit is on every PC, so it is not).</param>
public sealed record ShowContents(ShowManifest Manifest, bool HasMix, int Channels, int Buses, int Scenes, int Snapshots, int Presets, int Cues, int Macros, int Samples = 0)
{
    public int Layouts { get; init; }
    /// <summary>The recordings, plugins and samples the project uses, as they were when it was saved.</summary>
    public IReadOnlyList<AssetRef> Assets { get; init; } = [];
    /// <summary>The desk's console settings saved with it (failsafe scenes and the like), or null in an older file.</summary>
    public ConsoleSettings? Console { get; init; }
}

/// <summary>
/// The console settings a project carries: how the failsafe and the X32 link behave. Network addresses, PINs
/// and the remote's settings belong to the PC, so they stay on it.
/// </summary>
public sealed record ConsoleSettings
{
    public bool ShadowMix { get; init; } = true;
    public bool FollowDesk { get; init; }
    public int DeskScene { get; init; }
    public int ConsoleScene { get; init; } = 1;
    public int TimeoutMs { get; init; } = 500;
    public bool X32Surface { get; init; }
}

/// <summary>
/// NEX-Audio projects (.nexa): the whole desk in one file to keep, copy to a USB stick or send to another
/// church. Inside is a zip of the mix (channels, routing, groups, effects and plugin settings), scenes,
/// snapshots, presets, routing layouts, the cue list and macros, the drum samples in use, the console
/// settings, and a list of the recordings and plugins it uses. Recordings stay outside (they are large):
/// the list says where they were, so they can be found again or collected next to the project.
/// The PC's own settings (the X32's address, the remote's PINs, the recorder's folder) stay on the PC.
/// Older show files (.nexshow) open the same way.
/// </summary>
public static partial class ShowFiles
{
    public const string Extension = ".nexa";
    /// <summary>Show files saved before projects. Still opened, never written.</summary>
    public const string OldExtension = ".nexshow";

    /// <summary>A project or an older show file, by its name.</summary>
    public static bool IsProjectFile(string path) =>
        path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) || path.EndsWith(OldExtension, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^(mix|show|console|assets)\.json$|^(scenes|snapshots|presets|routing)/[A-Za-z0-9_-]{1,40}\.json$|^drums/[A-Za-z0-9 _()'&+,-]{1,40}/[A-Za-z0-9 _()'&+,-]{1,40}\.wav$")]
    private static partial Regex AllowedEntry();

    private static readonly string[] Folders = ["scenes", "snapshots", "presets", "routing"];
    private static readonly JsonSerializerOptions Json = new(MixState.Json) { WriteIndented = true };

    /// <summary>
    /// Copies a file into the show file without stopping the desk from saving over it meanwhile
    /// (on Windows, a file open only for reading cannot be replaced).
    /// </summary>
    private static void AddShared(ZipArchive zip, string file, string entry)
    {
        using var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var dst = zip.CreateEntry(entry, CompressionLevel.Optimal).Open();
        src.CopyTo(dst);
    }

    /// <summary>
    /// Writes the desk's files into one project file, safely: it is written to a temporary file next to it,
    /// read back and checked, and only then put in place. The file it replaces is kept as "name.nexa.bak",
    /// so a power cut or a full USB stick never leaves a half-written project as the only copy.
    /// </summary>
    public static void Export(string dataDir, string file, string name, string by, ConsoleSettings? console = null,
        IReadOnlyList<AssetRef>? assets = null, string? appVersion = null)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(file));
        if (dir is not null) Directory.CreateDirectory(dir);
        var tmp = file + ".tmp";
        try { File.Delete(tmp); } catch (Exception) { }
        using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            var manifest = new ShowManifest(ShowManifest.FormatName, ShowManifest.CurrentVersion, name, DateTime.UtcNow, by, "NEX-Audio") { AppVersion = appVersion };
            var e = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
            using (var w = new StreamWriter(e.Open())) w.Write(JsonSerializer.Serialize(manifest, Json));
            if (console is not null) Write(zip, "console.json", console);
            Write(zip, "assets.json", assets ?? ProjectAssets.Find(dataDir));
            foreach (var top in new[] { "mix.json", "show.json" })
            {
                var f = Path.Combine(dataDir, top);
                if (File.Exists(f)) AddShared(zip, f, top);
            }
            foreach (var folder in Folders)
            {
                var d = Path.Combine(dataDir, folder);
                if (!Directory.Exists(d)) continue;
                foreach (var f in Directory.EnumerateFiles(d, "*.json"))
                {
                    var entry = $"{folder}/{Path.GetFileName(f)}";
                    if (AllowedEntry().IsMatch(entry)) AddShared(zip, f, entry);
                }
            }
            // The drum trigger samples, so the show sounds the same on another PC.
            var drums = Path.Combine(dataDir, "drums");
            if (Directory.Exists(drums))
                foreach (var kit in Directory.EnumerateDirectories(drums))
                {
                    if (string.Equals(Path.GetFileName(kit), Drums.DrumLibrary.StarterKit, StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (var f in Directory.EnumerateFiles(kit, "*.wav"))
                    {
                        var entry = $"drums/{Path.GetFileName(kit)}/{Path.GetFileName(f)}";
                        if (AllowedEntry().IsMatch(entry)) AddShared(zip, f, entry);
                    }
                }
        }
        // Read it back before trusting it.
        try { Read(tmp, null); }
        catch (Exception ex)
        {
            try { File.Delete(tmp); } catch (Exception) { }
            throw new InvalidOperationException("The project could not be saved properly (" + ex.Message + "). The old file was left as it was.");
        }
        if (File.Exists(file))
        {
            try { File.Copy(file, file + ".bak", true); } catch (Exception) { }
        }
        File.Move(tmp, file, true);
    }

    private static void Write<T>(ZipArchive zip, string entry, T value)
    {
        var e = zip.CreateEntry(entry, CompressionLevel.Optimal);
        using var w = new StreamWriter(e.Open());
        w.Write(JsonSerializer.Serialize(value, Json));
    }

    /// <summary>Opens and checks a show file without changing anything. Throws with a plain message if it is not right.</summary>
    public static ShowContents Inspect(string file) => Read(file, null);

    /// <summary>
    /// Puts a show file's scenes, snapshots, presets, cue list and macros on this desk, and its mix too when
    /// takeMix is set. Everything is checked before anything is replaced.
    /// </summary>
    public static ShowContents Import(string dataDir, string file, bool takeMix)
    {
        var staging = Path.Combine(dataDir, ".opening");
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        Directory.CreateDirectory(staging);
        try
        {
            var contents = Read(file, staging);
            foreach (var folder in Folders)
            {
                var dst = Path.Combine(dataDir, folder);
                Directory.CreateDirectory(dst);
                foreach (var old in Directory.EnumerateFiles(dst, "*.json")) File.Delete(old);
                var src = Path.Combine(staging, folder);
                if (!Directory.Exists(src)) continue;
                foreach (var f in Directory.EnumerateFiles(src, "*.json")) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            }
            // Drum samples join the library (a sample of the same name is replaced by the show's).
            var drums = Path.Combine(staging, "drums");
            if (Directory.Exists(drums))
                foreach (var kit in Directory.EnumerateDirectories(drums))
                {
                    var dst = Path.Combine(dataDir, "drums", Path.GetFileName(kit));
                    Directory.CreateDirectory(dst);
                    foreach (var f in Directory.EnumerateFiles(kit, "*.wav")) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
                }
            var show = Path.Combine(staging, "show.json");
            if (File.Exists(show)) File.Copy(show, Path.Combine(dataDir, "show.json"), true);
            else File.WriteAllText(Path.Combine(dataDir, "show.json"), JsonSerializer.Serialize(new ShowState { Name = contents.Manifest.Name }, Json));
            if (takeMix && contents.HasMix) File.Copy(Path.Combine(staging, "mix.json"), Path.Combine(dataDir, "mix.json"), true);
            return contents;
        }
        finally
        {
            try { Directory.Delete(staging, true); }
            catch (Exception) { }
        }
    }

    private static ShowContents Read(string file, string? extractTo)
    {
        if (!File.Exists(file)) throw new InvalidOperationException("That project file could not be found.");
        ZipArchive zip;
        try { zip = ZipFile.OpenRead(file); }
        catch (Exception) { throw new InvalidOperationException("That file is not a NEX-Audio project, or it is damaged."); }
        using (zip)
        {
            var me = zip.GetEntry("manifest.json") ?? throw new InvalidOperationException("That file is not a NEX-Audio project, or it is damaged.");
            var manifest = Parse<ShowManifest>(me, "manifest.json");
            if (manifest.Format is not (ShowManifest.FormatName or ShowManifest.OldFormatName))
                throw new InvalidOperationException("That file is not a NEX-Audio project.");
            if (manifest.Version > ShowManifest.CurrentVersion)
                throw new InvalidOperationException($"That project was saved by a newer NEX-Audio{(manifest.AppVersion is { } v ? $" ({v})" : "")}. Update NEX-Audio on this PC first; nothing was changed.");

            bool hasMix = false;
            int channels = 0, buses = 0, scenes = 0, snaps = 0, presets = 0, cues = 0, macros = 0, samples = 0, layouts = 0;
            IReadOnlyList<AssetRef> assets = [];
            ConsoleSettings? console = null;
            long total = 0;
            foreach (var e in zip.Entries)
            {
                if (e.FullName == "manifest.json" || e.FullName.EndsWith('/')) continue;
                if (e.FullName == "snapshots/order.json")
                {
                    Copy(e, extractTo);
                    continue;
                }
                if (!AllowedEntry().IsMatch(e.FullName)) continue; // anything else is left out
                total += e.Length;
                if (total > 512L * 1024 * 1024) throw new InvalidOperationException("That file is far too big to be a NEX-Audio project.");
                switch (e.FullName.Split('/')[0])
                {
                    case "mix.json":
                    {
                        using var r = new StreamReader(e.Open());
                        MixState? mix;
                        try { mix = MixState.FromJson(r.ReadToEnd()); }
                        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidDataException) { mix = null; }
                        if (mix is null) throw new InvalidOperationException("The mix in that project is damaged, so nothing was changed.");
                        hasMix = true;
                        channels = mix.Channels.Count;
                        buses = mix.Buses.Count;
                        break;
                    }
                    case "show.json":
                    {
                        var s = Parse<ShowState>(e, "the cue list");
                        s.Repair();
                        cues = s.Cues.Count;
                        macros = s.Macros.Count;
                        break;
                    }
                    case "scenes":
                        Parse<SavedMix>(e, "a scene");
                        scenes++;
                        break;
                    case "snapshots":
                        Parse<SavedMix>(e, "a snapshot");
                        snaps++;
                        break;
                    case "presets":
                        Parse<ChannelPreset>(e, "a preset");
                        presets++;
                        break;
                    case "drums":
                        samples++;
                        break;
                    case "routing":
                        Parse<RoutingLayout>(e, "a routing layout");
                        layouts++;
                        break;
                    case "console.json":
                        console = Parse<ConsoleSettings>(e, "the console settings");
                        break;
                    case "assets.json":
                        assets = Parse<List<AssetRef>>(e, "the list of recordings and plugins");
                        break;
                }
                Copy(e, extractTo);
            }
            return new ShowContents(manifest, hasMix, channels, buses, scenes, snaps, presets, cues, macros, samples)
            {
                Layouts = layouts, Assets = assets, Console = console,
            };
        }
    }

    private static T Parse<T>(ZipArchiveEntry e, string what)
    {
        try
        {
            using var s = e.Open();
            return JsonSerializer.Deserialize<T>(s, Json) ?? throw new JsonException();
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or NotSupportedException)
        {
            throw new InvalidOperationException($"Part of that project ({what}) is damaged, so nothing was changed.");
        }
    }

    private static void Copy(ZipArchiveEntry e, string? root)
    {
        if (root is null) return;
        var dst = Path.GetFullPath(Path.Combine(root, e.FullName.Replace('/', Path.DirectorySeparatorChar)));
        if (!dst.StartsWith(Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
        e.ExtractToFile(dst, true);
    }

    // ---- Backups ---------------------------------------------------------------------------------

    public static string BackupDir(string dataDir) => Path.Combine(dataDir, "backups");

    /// <summary>Saves a backup of the whole desk and keeps the newest 40.</summary>
    public static string Backup(string dataDir, string reason, string by)
    {
        var dir = BackupDir(dataDir);
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, $"{DateTime.Now:yyyyMMdd-HHmmss} {reason}{Extension}");
        Export(dataDir, file, reason, by);
        foreach (var old in Directory.EnumerateFiles(dir).Where(IsProjectFile).OrderByDescending(File.GetLastWriteTimeUtc).Skip(40))
            try { File.Delete(old); } catch (Exception) { }
        return file;
    }

    public static IReadOnlyList<BackupInfo> Backups(string dataDir)
    {
        var dir = BackupDir(dataDir);
        if (!Directory.Exists(dir)) return [];
        return Directory.EnumerateFiles(dir).Where(IsProjectFile)
            .Select(f => new FileInfo(f))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Select(f =>
            {
                var n = Path.GetFileNameWithoutExtension(f.Name);
                var reason = n.Length > 16 ? n[16..] : "";
                return new BackupInfo(f.Name, n, f.LastWriteTimeUtc, f.Length, reason);
            })
            .ToList();
    }

    /// <summary>The full path of a backup by its file name (never outside the backups folder).</summary>
    public static string? BackupPath(string dataDir, string name)
    {
        if (name.Contains('/') || name.Contains('\\') || name.Contains("..")) return null;
        var f = Path.Combine(BackupDir(dataDir), name);
        return File.Exists(f) ? f : null;
    }
}
