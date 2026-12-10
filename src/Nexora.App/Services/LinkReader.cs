using System.Diagnostics;
using System.Text.Json;
using Nexora.Core.Config;
using Nexora.Core.Model;

namespace Nexora.App.Services;

/// <summary>
/// Reads a YouTube, Facebook or other page link into the stream address the player opens, with yt-dlp (bundled
/// with NEXORA, with Deno for YouTube's checks). A copy lives in NEXORA's data folder so it can update itself: once
/// a day while the Live Output PC is on, and straight away when a link stops reading.
/// </summary>
public static class LinkReader
{
    public sealed record Result(string Video, string? Audio, string? Problem, string? UserAgent = null, string? Referer = null)
    {
        public bool Ok => Problem is null && Video.Length > 0;
    }

    private sealed record State(DateTime CheckedUtc, string? Version);

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static State? _state;
    private static bool _updating;
    private static bool _copied;

    /// <summary>Where the working copy lives (it may replace itself when it updates).</summary>
    public static string Dir => AppPaths.Ensure(Path.Combine(AppPaths.Root, "tools", "yt-dlp"));

    private static string Exe => OperatingSystem.IsWindows() ? "yt-dlp.exe" : "yt-dlp";
    private static string DenoExe => OperatingSystem.IsWindows() ? "deno.exe" : "deno";
    private static string BundledDir => Path.Combine(AppContext.BaseDirectory, "yt-dlp");
    private static string StateFile => Path.Combine(Dir, "state.json");

    /// <summary>yt-dlp to run: the working copy, else the bundled one, else one on PATH (on test PCs).</summary>
    public static string? ExePath
    {
        get
        {
            EnsureCopied();
            foreach (var p in new[] { Path.Combine(Dir, Exe), Path.Combine(BundledDir, Exe) })
                if (File.Exists(p)) return p;
            return OnPath(Exe);
        }
    }

    private static string? DenoPath
    {
        get
        {
            foreach (var p in new[] { Path.Combine(Dir, DenoExe), Path.Combine(BundledDir, DenoExe) })
                if (File.Exists(p)) return p;
            return OnPath(DenoExe);
        }
    }

    private static string? OnPath(string exe)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            try
            {
                if (dir.Trim().Length == 0) continue;
                var p = Path.Combine(dir.Trim(), exe);
                if (File.Exists(p)) return p;
            }
            catch { }
        }
        return null;
    }

    /// <summary>
    /// The bundled copy goes to the data folder the first time, and again when a NEXORA update brings a newer one
    /// than the working copy has updated itself to.
    /// </summary>
    private static readonly object CopyGate = new();

    /// <summary>Copies yt-dlp and Deno into the data folder if needed (about 100 MB the first time: call it off the UI thread).</summary>
    public static void Prepare()
    {
        if (_copied) return;
        lock (CopyGate)
        {
            if (_copied) return;
            EnsureCopiedCore();
            _copied = true;
        }
    }

    private static void EnsureCopied() => Prepare();

    private static void EnsureCopiedCore()
    {
        try
        {
            var bundled = Path.Combine(BundledDir, Exe);
            if (!File.Exists(bundled)) return;
            var working = Path.Combine(Dir, Exe);
            var bundledVersion = ReadVersionFile(Path.Combine(BundledDir, "version.txt"));
            var workingVersion = Load().Version;
            if (!File.Exists(working) || StreamLinks.Newer(bundledVersion, workingVersion))
            {
                File.Copy(bundled, working, true);
                Save(new State(DateTime.MinValue, bundledVersion));
            }
            var deno = Path.Combine(BundledDir, DenoExe);
            var denoWorking = Path.Combine(Dir, DenoExe);
            if (File.Exists(deno) && (!File.Exists(denoWorking) || new FileInfo(deno).Length != new FileInfo(denoWorking).Length))
                File.Copy(deno, denoWorking, true);
        }
        catch (Exception ex) { AppLog.Write("yt-dlp copy: " + ex.Message); }
    }

    private static string? ReadVersionFile(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path).Trim() : null; }
        catch { return null; }
    }

    private static State Load()
    {
        if (_state is not null) return _state;
        try { _state = File.Exists(StateFile) ? JsonSerializer.Deserialize<State>(File.ReadAllText(StateFile)) : null; }
        catch { _state = null; }
        return _state ??= new State(DateTime.MinValue, null);
    }

    private static void Save(State s)
    {
        _state = s;
        try { File.WriteAllText(StateFile, JsonSerializer.Serialize(s)); }
        catch (Exception ex) { AppLog.Write("yt-dlp state: " + ex.Message); }
    }

    /// <summary>For the Media section: "yt-dlp 2026.11.20 · checked for updates today".</summary>
    public static string Describe()
    {
        if (_updating) return "Updating yt-dlp…";
        if (!_copied) return "Getting yt-dlp ready…";
        if (ExePath is null) return "yt-dlp is missing on this PC: YouTube and Facebook links cannot be read (HLS, RTMP and RTSP still play).";
        var s = Load();
        var v = s.Version is { } ver ? "yt-dlp " + ver : "yt-dlp";
        if (s.CheckedUtc == DateTime.MinValue) return v + " · not checked for updates yet";
        var local = s.CheckedUtc.ToLocalTime();
        var when = local.Date == DateTime.Today ? "today " + local.ToString("HH:mm") : local.Date == DateTime.Today.AddDays(-1) ? "yesterday" : local.ToString("d MMM");
        return $"{v} · checked for updates {when}";
    }

    /// <summary>Looks for a newer yt-dlp if the last look was long enough ago (or always, when forced).</summary>
    public static async Task<bool> UpdateAsync(bool force = false, TimeSpan? ifOlderThan = null)
    {
        var s = Load();
        if (!force && DateTime.UtcNow - s.CheckedUtc < (ifOlderThan ?? TimeSpan.FromHours(20))) return false;
        if (ExePath is not { } exe) return false;
        if (!await Gate.WaitAsync(0)) return false;
        _updating = true;
        try
        {
            var before = s.Version ?? (await RunAsync(exe, ["--version"], TimeSpan.FromSeconds(30))).Out.Trim();
            // Only the copy in the data folder can replace itself (the install folder may be read-only).
            var (code, output, error) = await RunAsync(exe, ["-U"], TimeSpan.FromMinutes(3));
            var after = (await RunAsync(exe, ["--version"], TimeSpan.FromSeconds(30))).Out.Trim();
            if (after.Length == 0) after = before;
            Save(new State(DateTime.UtcNow, after.Length > 0 ? after : null));
            AppLog.Write(after != before
                ? $"yt-dlp updated from {before} to {after}"
                : $"yt-dlp {after}: {(code == 0 ? "up to date" : "update check failed: " + StreamLinks.LastLine(error + "\n" + output))}");
            return after != before;
        }
        catch (Exception ex)
        {
            AppLog.Write("yt-dlp update: " + ex.Message);
            return false;
        }
        finally
        {
            _updating = false;
            Gate.Release();
        }
    }

    /// <summary>Reads a page link into the stream address (and a separate sound address when the site splits them).</summary>
    public static async Task<Result> ReadAsync(string url, int maxHeight, CancellationToken ct = default)
    {
        if (ExePath is not { } exe) return new Result("", null, "yt-dlp is missing on this PC, so this link cannot be read. Reinstall NEXORA, or use the stream's .m3u8 address.");
        // -j gives the addresses with the headers the site wants the player to send (-g gives the addresses alone).
        var args = new List<string> { "--no-playlist", "--no-warnings", "--no-progress", "-j", "-f", StreamLinks.Format(maxHeight), "-S", "res,vcodec:h264,acodec:m4a" };
        if (DenoPath is { } deno) { args.Add("--js-runtimes"); args.Add("deno:" + deno); }
        args.Add("--");
        args.Add(url);
        var (code, output, error) = await RunAsync(exe, args, TimeSpan.FromSeconds(45), ct);
        if (code == 0 && StreamLinks.ParseInfo(output) is { } link)
        {
            AppLog.Write($"Stream link read: {StreamLinks.Describe(url)}, {link.Detail}{(link.Audio is null ? "" : ", separate sound")}");
            return new Result(link.Video, link.Audio, null, link.UserAgent, link.Referer);
        }
        var why = StreamLinks.Explain(error + "\n" + (code == 0 ? "" : output));
        AppLog.Write($"Stream link not read ({StreamLinks.Describe(url)}, exit {code}): {StreamLinks.LastLine(error + "\n" + output)}");
        return new Result("", null, why);
    }

    private static async Task<(int Code, string Out, string Err)> RunAsync(string exe, IEnumerable<string> args, TimeSpan timeout, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("yt-dlp did not start.");
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            return (-1, "", ct.IsCancellationRequested ? "Stopped." : "ERROR: Reading the link timed out.");
        }
        return (p.ExitCode, await outTask, await errTask);
    }
}
