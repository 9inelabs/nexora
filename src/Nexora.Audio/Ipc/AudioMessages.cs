using System.Text.Json;
using System.Text.Json.Serialization;
using Nexora.Audio.Engine;
using Nexora.Audio.Mix;

namespace Nexora.Audio.Ipc;

public enum EngineState
{
    /// <summary>No driver open: the X32's outputs fed from NEX-Audio are silent.</summary>
    Stopped,
    Starting,
    Running,
    /// <summary>NEX-Audio wants to run but the driver failed or stopped sending audio. It keeps trying.</summary>
    Problem,
}

/// <summary>The result of one round-trip latency test.</summary>
public sealed record LatencyResult(
    int Output,
    int Input,
    IReadOnlyList<long> Rounds,
    long? MedianSamples,
    double SampleRate,
    DateTime AtUtc)
{
    public double? Milliseconds => MedianSamples is { } s ? s * 1000.0 / SampleRate : null;
    public int Heard => Rounds.Count(r => r >= 0);
}

/// <summary>Everything the NEX-Audio screen shows about the engine.</summary>
public sealed record EngineStatus(
    EngineState State,
    string Message,
    string? Driver,
    IReadOnlyList<string> Drivers,
    double SampleRate,
    int BufferSize,
    IReadOnlyList<int> BufferSizes,
    int Inputs,
    int Outputs,
    IReadOnlyList<string> InputNames,
    IReadOnlyList<string> OutputNames,
    int InputLatency,
    int OutputLatency,
    string SampleType,
    double LoadAverage,
    double LoadPeak,
    long LateBuffers,
    long DriverProblems,
    int Restarts,
    bool HasSettingsPanel,
    IReadOnlyList<int> Patch,
    bool LatencyRunning,
    LatencyResult? Latency,
    string EngineVersion,
    DateTime RunningSinceUtc)
{
    /// <summary>The rates the driver can run at, and the one asked for (0: the driver's own setting).</summary>
    public IReadOnlyList<double> SampleRates { get; init; } = [];
    public double WantedRate { get; init; }
    /// <summary>Dropouts (late buffers and driver problems) in the last 10 minutes.</summary>
    public long RecentDropouts { get; init; }
    /// <summary>The sample rate the driver really runs at, measured (0 while measuring).</summary>
    public double MeasuredRate { get; init; }
    /// <summary>Buffers where the mix failed and the plain patch played, and samples silenced for not being numbers.</summary>
    public long MixFaults { get; init; }
    public long BadSamples { get; init; }
    public string? LastFault { get; init; }
    /// <summary>Times the driver was lost (stopped sending, or asked to be opened again) since the engine started.</summary>
    public int DeviceLosses { get; init; }
    public DateTime? LastLossUtc { get; init; }
    /// <summary>The test device's pretend cable is pulled (Diagnostics page).</summary>
    public bool PretendUnplugged { get; init; }

    public static EngineStatus Empty { get; } = new(EngineState.Stopped, "", null, [], 0, 0, [], 0, 0, [], [], 0, 0, "", 0, 0, 0, 0, 0, false, [], false, null, "", DateTime.MinValue);

    /// <summary>The driver's own figure for the round trip (in plus out), in milliseconds.</summary>
    public double DriverRoundTripMs => SampleRate > 0 ? (InputLatency + OutputLatency) * 1000.0 / SampleRate : 0;
    public double BufferMs => SampleRate > 0 ? BufferSize * 1000.0 / SampleRate : 0;
}

/// <summary>Messages between the NEX-Audio screen and the engine process, one JSON object per line.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "t")]
[JsonDerivedType(typeof(StatusMsg), "status")]
[JsonDerivedType(typeof(MetersMsg), "meters")]
[JsonDerivedType(typeof(NoticeMsg), "notice")]
[JsonDerivedType(typeof(OpenDriverMsg), "open")]
[JsonDerivedType(typeof(CloseDriverMsg), "close")]
[JsonDerivedType(typeof(SetPatchMsg), "patch")]
[JsonDerivedType(typeof(LatencyTestMsg), "latency")]
[JsonDerivedType(typeof(DriverPanelMsg), "panel")]
[JsonDerivedType(typeof(RefreshDriversMsg), "drivers")]
[JsonDerivedType(typeof(ResetClipsMsg), "clips")]
[JsonDerivedType(typeof(QuitMsg), "quit")]
[JsonDerivedType(typeof(MixStateMsg), "mix")]
[JsonDerivedType(typeof(MixChangedMsg), "mixset")]
[JsonDerivedType(typeof(DeskStatusMsg), "desk")]
[JsonDerivedType(typeof(MixMetersMsg), "mixmeters")]
[JsonDerivedType(typeof(SetMixMsg), "set")]
[JsonDerivedType(typeof(DeskCommandMsg), "cmd")]
[JsonDerivedType(typeof(PreviewMsg), "preview")]
[JsonDerivedType(typeof(ShowInspectMsg), "showinfo")]
[JsonDerivedType(typeof(LaptopHelloMsg), "lhello")]
[JsonDerivedType(typeof(LaptopLoginMsg), "llogin")]
[JsonDerivedType(typeof(LaptopResultMsg), "lresult")]
[JsonDerivedType(typeof(FileMsg), "file")]
public abstract record AudioMessage
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public string ToLine() => JsonSerializer.Serialize(this, Json);

    public static AudioMessage? FromLine(string line)
    {
        try { return JsonSerializer.Deserialize<AudioMessage>(line, Json); }
        catch (JsonException) { return null; }
    }
}

// Engine to screen
public sealed record StatusMsg(EngineStatus Status) : AudioMessage;

/// <summary>Peak levels since the last meters message, 0 to 1, about 30 times a second.</summary>
public sealed record MetersMsg(float[] In, float[] Out, bool[] InClip, bool[] OutClip) : AudioMessage;

public sealed record NoticeMsg(string Text, bool IsError) : AudioMessage;

// Screen to engine
public sealed record OpenDriverMsg(string Driver, int BufferSize, double SampleRate = 0) : AudioMessage;
public sealed record CloseDriverMsg : AudioMessage;
public sealed record SetPatchMsg(int[] Patch) : AudioMessage;
public sealed record LatencyTestMsg(int Output, int Input) : AudioMessage;
public sealed record DriverPanelMsg : AudioMessage;
public sealed record RefreshDriversMsg : AudioMessage;
public sealed record ResetClipsMsg : AudioMessage;
/// <summary>Stops the sound and closes the engine process (only when someone presses Shut down engine).</summary>
public sealed record QuitMsg : AudioMessage;

// ---- The desk (Phases 2 to 5) ----

/// <summary>The whole mix (when a screen connects, and after a change to its shape or a scene recall).</summary>
public sealed record MixStateMsg(MixState Mix, long Rev) : AudioMessage;

/// <summary>One setting changed (by any screen, or on the X32): apply it with MixParams.Apply.</summary>
public sealed record MixChangedMsg(string Path, JsonElement Value, long Rev) : AudioMessage;

public sealed record DeskStatusMsg(DeskStatus Desk) : AudioMessage;

/// <summary>
/// Strip levels since the last message, for every strip in mix order (channels, buses, main, mono, stream),
/// with the solo bus, the stream's loudness and the analyser. Phase is the stereo correlation of the main and the stream
/// (+1 to -1, NaN when too quiet).
/// </summary>
public sealed record MixMetersMsg(
    float[] In, float[] L, float[] R, float[] Gate, float[] Comp, float[] Rack, bool[] GateClosed,
    float MonitorL, float MonitorR, LoudnessReading? Loudness, float[]? Spectrum, float[]? DynEq = null, float[]? Cost = null,
    float[]? Phase = null, float[]? Trigger = null, Engine.TriggerLive? TriggerLive = null, float[]? Pre = null) : AudioMessage;

/// <summary>Change one mix setting by its path, for example "ch3.fader" or "ch3.send.mix1.level".</summary>
public sealed record SetMixMsg(string Path, JsonElement Value) : AudioMessage;

/// <summary>A desk command (add a bus, save a scene, arm the failsafe…). See EngineServer for the list.</summary>
public sealed record DeskCommandMsg(string Cmd, Dictionary<string, string>? Args = null, JsonElement? Data = null) : AudioMessage
{
    public string? Arg(string name) => Args is not null && Args.TryGetValue(name, out var v) ? v : null;
}

/// <summary>The answer to scene.preview or cue.preview: what the recall would change.</summary>
public sealed record PreviewMsg(RecallPreview? Preview, string? Error = null) : AudioMessage;

/// <summary>The answer to show.inspect: what a show file holds, before opening it.</summary>
public sealed record ShowInspectMsg(string File, Show.ShowContents? Contents, string? Error = null) : AudioMessage;

// ---- The admin remote: NEX-Audio on a laptop runs this desk over the church network ----

/// <summary>Sound PC to laptop, first thing: a random challenge to sign with the laptop PIN.</summary>
public sealed record LaptopHelloMsg(string Challenge, string PcName, string Version) : AudioMessage;

/// <summary>Laptop to sound PC: the signed challenge, and who is asking.</summary>
public sealed record LaptopLoginMsg(string Proof, string Laptop, string User, string Version) : AudioMessage;

/// <summary>Sound PC to laptop: in, or why not. After an OK the laptop gets everything the sound PC's own screen gets.</summary>
public sealed record LaptopResultMsg(bool Ok, string? Error = null) : AudioMessage;

/// <summary>
/// A file carried over the admin remote (a show, a drum sample): the answer to file.put (where the sound PC
/// keeps it) and to file.get (its contents, base64).
/// </summary>
public sealed record FileMsg(string Id, string Path, string? Data = null, string? Error = null) : AudioMessage;
