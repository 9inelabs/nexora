using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using SherpaOnnx;

namespace Nexora.App.Speech;

/// <summary>
/// The fast listening engine: <c>Nexora.exe --listen-engine --model &lt;folder&gt; [--threads 2]</c>, a separate process
/// started by <see cref="FastRecognizer"/> while listening. It reads 16 kHz mono sound from standard input
/// (little-endian 32-bit floats) and writes one JSON line per event to standard output:
/// <code>
///   {"k":"ready","t":"model name"}                       the model is loaded
///   {"k":"p","t":"john chapter three","a":12.48,"ms":4}  the words of the sentence so far, whenever they change
///   {"k":"f","t":"john chapter three verse sixteen",…}   the sentence ended (a pause)
///   {"k":"err","t":"…"}                                  something went wrong (the process then ends)
/// </code>
/// "a" is the seconds of sound read when the words were found (to measure the delay); "ms" is the last step's work.
/// Its own process keeps sherpa-onnx's ONNX runtime (in the Listen folder) apart from the meaning model's, and a
/// problem in it can never freeze NEXORA's screen.
/// </summary>
public static class ListenEngine
{
    public const string Folder = "Listen";

    public static int Run(string[] args)
    {
        var model = Arg(args, "--model") ?? "";
        var threads = int.TryParse(Arg(args, "--threads"), out var n) ? Math.Clamp(n, 1, 8) : 2;
        var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };

        void Send(string kind, string text, double at = 0, double ms = 0)
        {
            var line = JsonSerializer.Serialize(new Dictionary<string, object> { ["k"] = kind, ["t"] = text, ["a"] = Math.Round(at, 3), ["ms"] = Math.Round(ms, 1) });
            stdout.WriteLine(line);
        }

        try
        {
            UseListenFolder();
            var recognizer = Load(model, threads);
            var stream = recognizer.CreateStream();
            Send("ready", Path.GetFileName(Path.TrimEndingDirectorySeparator(model)));

            using var stdin = Console.OpenStandardInput();
            // 50 ms of sound at a time: small enough to keep the delay down, big enough not to waste time on overhead.
            var bytes = new byte[800 * 4];
            var samples = new float[800];
            long read = 0;
            var fill = 0;
            var last = "";
            while (true)
            {
                var got = stdin.Read(bytes, fill, bytes.Length - fill);
                if (got <= 0) break;
                fill += got;
                var whole = fill / 4;
                if (whole == 0) continue;
                Buffer.BlockCopy(bytes, 0, samples, 0, whole * 4);
                var chunk = whole == samples.Length ? samples : samples[..whole];
                var rest = fill - whole * 4;
                if (rest > 0) Buffer.BlockCopy(bytes, whole * 4, bytes, 0, rest);
                fill = rest;
                read += whole;

                stream.AcceptWaveform(16000, chunk);
                var t0 = Stopwatch.GetTimestamp();
                while (recognizer.IsReady(stream)) recognizer.Decode(stream);
                var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                var text = Clean(recognizer.GetResult(stream).Text);
                var at = read / 16000.0;
                if (text != last && text.Length > 0)
                {
                    Send("p", text, at, ms);
                    last = text;
                }
                if (recognizer.IsEndpoint(stream))
                {
                    if (last.Length > 0) Send("f", last, at, ms);
                    recognizer.Reset(stream);
                    last = "";
                }
            }
            if (last.Length > 0) Send("f", last, read / 16000.0, 0);
            return 0;
        }
        catch (Exception ex)
        {
            Send("err", ex.Message);
            return 1;
        }
    }

    private static string? Arg(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static string Clean(string s) => string.Join(' ', s.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>sherpa-onnx's native library (and the ONNX runtime next to it) come from the Listen folder.</summary>
    private static void UseListenFolder()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, Folder);
        NativeLibrary.SetDllImportResolver(typeof(OnlineRecognizer).Assembly, (name, _, _) =>
        {
            if (!name.Contains("sherpa-onnx-c-api")) return IntPtr.Zero;
            var file = OperatingSystem.IsWindows() ? "sherpa-onnx-c-api.dll" : OperatingSystem.IsMacOS() ? "libsherpa-onnx-c-api.dylib" : "libsherpa-onnx-c-api.so";
            var path = Path.Combine(dir, file);
            if (!File.Exists(path)) throw new DllNotFoundException($"The listening engine is missing from this install ({path}).");
            // Its ONNX runtime is in the same folder; on Windows an absolute path makes the loader look there first.
            if (!OperatingSystem.IsWindows())
            {
                var ort = Path.Combine(dir, "libonnxruntime.so");
                if (File.Exists(ort)) NativeLibrary.Load(ort);
            }
            return NativeLibrary.Load(path);
        });
    }

    private static OnlineRecognizer Load(string dir, int threads)
    {
        string Find(string start)
        {
            var all = Directory.GetFiles(dir, start + "*.onnx");
            // The smaller int8 file when there is one: much faster on a CPU, the same words.
            return all.FirstOrDefault(f => f.Contains(".int8.")) ?? all.FirstOrDefault()
                ?? throw new FileNotFoundException($"The listening model is incomplete: no {start} file in {dir}.");
        }

        var config = new OnlineRecognizerConfig();
        config.FeatConfig.SampleRate = 16000;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig.Transducer.Encoder = Find("encoder");
        config.ModelConfig.Transducer.Decoder = Find("decoder");
        config.ModelConfig.Transducer.Joiner = Find("joiner");
        config.ModelConfig.Tokens = Path.Combine(dir, "tokens.txt");
        config.ModelConfig.NumThreads = threads;
        config.ModelConfig.Provider = "cpu";
        config.ModelConfig.Debug = 0;
        // Bible words (book names, "chapter", "verse", translations) are favoured; that needs beam search and the
        // model's word-piece vocabulary, both kept in the Listen folder.
        var hot = Path.Combine(AppContext.BaseDirectory, Folder, "hotwords.txt");
        var vocab = File.Exists(Path.Combine(dir, "bpe.vocab")) ? Path.Combine(dir, "bpe.vocab") : Path.Combine(AppContext.BaseDirectory, Folder, "bpe.vocab");
        if (File.Exists(hot) && File.Exists(vocab))
        {
            config.DecodingMethod = "modified_beam_search";
            config.MaxActivePaths = 4;
            config.HotwordsFile = hot;
            config.HotwordsScore = 2.0f;
            config.ModelConfig.ModelingUnit = "bpe";
            config.ModelConfig.BpeVocab = vocab;
        }
        else config.DecodingMethod = "greedy_search";
        config.EnableEndpoint = 1;
        // A sentence ends after 0.8 s of quiet following speech, or after 20 s in any case.
        config.Rule1MinTrailingSilence = 2.4f;
        config.Rule2MinTrailingSilence = 0.8f;
        config.Rule3MinUtteranceLength = 20f;
        return new OnlineRecognizer(config);
    }
}
