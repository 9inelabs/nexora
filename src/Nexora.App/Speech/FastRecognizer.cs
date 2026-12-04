using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Nexora.App.Services;
using Nexora.Core.Config;

namespace Nexora.App.Speech;

/// <summary>The fast listening model: a streaming English recogniser that writes words down as they are spoken.</summary>
public static class FastModel
{
    public const string FolderName = "streaming-en";

    /// <summary>A copy saved on this PC (a newer or imported model) wins over the one that came with NEXORA.</summary>
    public static string? Path
    {
        get
        {
            foreach (var dir in new[] { System.IO.Path.Combine(AppPaths.SpeechDir, FolderName), System.IO.Path.Combine(AppContext.BaseDirectory, "Speech", "Models", FolderName) })
                if (Complete(dir)) return dir;
            return null;
        }
    }

    public static bool OnThisPc => Path is not null;

    public static bool EngineHere => File.Exists(System.IO.Path.Combine(AppContext.BaseDirectory, ListenEngine.Folder,
        OperatingSystem.IsWindows() ? "sherpa-onnx-c-api.dll" : "libsherpa-onnx-c-api.so"));

    private static bool Complete(string dir) =>
        Directory.Exists(dir) && File.Exists(System.IO.Path.Combine(dir, "tokens.txt"))
        && Directory.GetFiles(dir, "encoder*.onnx").Length > 0 && Directory.GetFiles(dir, "decoder*.onnx").Length > 0
        && Directory.GetFiles(dir, "joiner*.onnx").Length > 0;
}

/// <summary>
/// Runs the fast listening engine (<see cref="ListenEngine"/>) as a child process: sound goes in, words come out
/// within about half a second. Events arrive on a background thread.
/// </summary>
public sealed class FastRecognizer : IDisposable
{
    private readonly Process _process;
    private readonly BlockingCollection<float[]> _sound = new(boundedCapacity: 400);
    private readonly Thread _writer;
    private readonly Thread _reader;
    private long _pushed;
    private volatile bool _disposed;

    /// <summary>The words of the sentence so far (<c>final</c> false), or the finished sentence (true). Times in seconds of sound.</summary>
    public event Action<string, bool, double>? Words;
    /// <summary>The engine stopped by itself (crash or missing files), with the reason.</summary>
    public event Action<string>? Failed;

    public string Name { get; private set; } = "fast engine";
    public bool Ready { get; private set; }
    /// <summary>Seconds of sound handed to the engine so far.</summary>
    public double Pushed => Interlocked.Read(ref _pushed) / 16000.0;
    /// <summary>How far the words trail the sound handed over, on average (seconds).</summary>
    public double WordsBehind { get; private set; }
    /// <summary>The engine's work per step (ms), on average.</summary>
    public double StepMs { get; private set; }

    private FastRecognizer(Process p)
    {
        _process = p;
        _writer = new Thread(Write) { IsBackground = true, Name = "NEXORA fast listening in" };
        _reader = new Thread(Read) { IsBackground = true, Name = "NEXORA fast listening out" };
        _writer.Start();
        _reader.Start();
    }

    /// <summary>Starts the engine with the fast model, or returns null with the reason when it cannot run on this PC.</summary>
    public static FastRecognizer? TryStart(out string? problem)
    {
        problem = null;
        if (FastModel.Path is not { } model) { problem = "The fast listening model is not on this PC."; return null; }
        if (!FastModel.EngineHere) { problem = "The fast listening engine is missing from this install."; return null; }
        var exe = Environment.ProcessPath ?? System.IO.Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Nexora.exe" : "Nexora");
        var threads = Math.Clamp(Environment.ProcessorCount / 4, 1, 2);
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        foreach (var a in new[] { "--listen-engine", "--model", model, "--threads", threads.ToString() }) psi.ArgumentList.Add(a);
        try
        {
            var p = Process.Start(psi) ?? throw new InvalidOperationException("The fast listening engine did not start.");
            try { p.PriorityClass = ProcessPriorityClass.AboveNormal; } catch (Exception) { }
            p.ErrorDataReceived += (_, _) => { };
            p.BeginErrorReadLine();
            return new FastRecognizer(p);
        }
        catch (Exception ex)
        {
            problem = "The fast listening engine could not start: " + ex.Message;
            return null;
        }
    }

    /// <summary>Hands over sound (16 kHz mono). Never blocks: if the engine stalls, the oldest sound is dropped.</summary>
    public void Push(ReadOnlySpan<float> samples)
    {
        if (_disposed || samples.Length == 0) return;
        var copy = samples.ToArray();
        while (!_sound.TryAdd(copy)) _sound.TryTake(out _);
        Interlocked.Add(ref _pushed, copy.Length);
    }

    private void Write()
    {
        try
        {
            var stdin = _process.StandardInput.BaseStream;
            var bytes = Array.Empty<byte>();
            foreach (var chunk in _sound.GetConsumingEnumerable())
            {
                var n = chunk.Length * 4;
                if (bytes.Length < n) bytes = new byte[n];
                Buffer.BlockCopy(chunk, 0, bytes, 0, n);
                stdin.Write(bytes, 0, n);
                if (_sound.Count == 0) stdin.Flush();
            }
        }
        catch (Exception) when (_disposed) { }
        catch (Exception ex) { AppLog.Write("Fast listening (in): " + ex.Message); }
    }

    private void Read()
    {
        string? reason = null;
        try
        {
            while (_process.StandardOutput.ReadLine() is { } line)
            {
                using var doc = JsonDocument.Parse(line);
                var r = doc.RootElement;
                var kind = r.GetProperty("k").GetString();
                var text = r.GetProperty("t").GetString() ?? "";
                switch (kind)
                {
                    case "ready":
                        Name = "fast · " + text;
                        Ready = true;
                        AppLog.Write("Fast listening: " + text + " ready");
                        break;
                    case "p" or "f":
                        var at = r.GetProperty("a").GetDouble();
                        // How far behind the sound the words are: the engine's own backlog (sound sent, not yet read).
                        var behind = Math.Max(0, Pushed - at);
                        WordsBehind = WordsBehind == 0 ? behind : WordsBehind * 0.8 + behind * 0.2;
                        var ms = r.GetProperty("ms").GetDouble();
                        StepMs = StepMs == 0 ? ms : StepMs * 0.9 + ms * 0.1;
                        Words?.Invoke(text, kind == "f", at);
                        break;
                    case "err":
                        reason = text;
                        break;
                }
            }
        }
        catch (Exception ex) when (!_disposed) { reason ??= ex.Message; }
        catch (Exception) { }
        if (!_disposed)
        {
            reason ??= "the engine stopped";
            AppLog.Write("Fast listening stopped: " + reason);
            Failed?.Invoke(reason);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _sound.CompleteAdding();
        try { _process.StandardInput.Close(); } catch (Exception) { }
        try { if (!_process.WaitForExit(1500)) _process.Kill(); } catch (Exception) { }
        _process.Dispose();
    }
}
