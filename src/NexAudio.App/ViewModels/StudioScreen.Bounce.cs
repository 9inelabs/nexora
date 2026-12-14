using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.Audio.Studio;

namespace NexAudio.App.ViewModels;

/// <summary>Studio, phase 6: bouncing the session to files.</summary>
public sealed partial class StudioScreen
{
    public sealed record BounceChoice(string Key, string Text)
    {
        public override string ToString() => Text;
    }

    public IReadOnlyList<BounceChoice> BounceWhats { get; } =
    [
        new("mix", "Main mix, stereo"),
        new("tracks", "Stems, one file per track"),
        new("folders", "Stems, one file per folder"),
        new("markers", "Each marker as its own file"),
        new("aligned", "Tracks for another program (lined-up WAVs)"),
    ];

    public IReadOnlyList<BounceChoice> BounceLoudnesses { get; } =
    [
        new("", "As mixed"),
        new("-14", "Stream, −14 LUFS"),
        new("-16", "Podcast, −16 LUFS"),
        new("-9", "CD, −9 LUFS"),
    ];

    public IReadOnlyList<BounceChoice> BounceFormats { get; } =
    [
        new("pcm24", "WAV 24-bit"),
        new("float32", "WAV 32-bit float"),
        new("mp3-320", "MP3 320 kbit/s"),
        new("mp3-192", "MP3 192 kbit/s"),
        new("mp3-128", "MP3 128 kbit/s (speech, podcast)"),
    ];

    [ObservableProperty] private BounceChoice? _bounceWhat;
    [ObservableProperty] private BounceChoice? _bounceLoudness;
    [ObservableProperty] private BounceChoice? _bounceFormat;
    /// <summary>Bounce only the picked stretch (else the whole session, or from the chosen marker).</summary>
    [ObservableProperty] private bool _bounceStretch;
    /// <summary>A marker to bounce from (to the next one), or null.</summary>
    [ObservableProperty] private StudioMarkerRow? _bounceMarker;

    partial void OnBounceWhatChanged(BounceChoice? value) => RaiseBounce();
    partial void OnBounceLoudnessChanged(BounceChoice? value) => RaiseBounce();
    partial void OnBounceFormatChanged(BounceChoice? value) => RaiseBounce();

    partial void OnBounceStretchChanged(bool value)
    {
        if (value) BounceMarker = null;
        RaiseBounce();
    }

    partial void OnBounceMarkerChanged(StudioMarkerRow? value)
    {
        if (value is not null) BounceStretch = false;
        RaiseBounce();
    }

    private string WhatKey => (BounceWhat ?? BounceWhats[0]).Key;

    /// <summary>The stretch to bounce, in seconds.</summary>
    private (double From, double To) BouncePart()
    {
        var len = _session is { } s ? s.Length / Rate : 0;
        if (BounceStretch && HasRange) return (RangeFrom, Math.Min(RangeTo, len));
        if (BounceMarker is { } m)
        {
            var next = Markers.Where(x => x.At > m.At + 0.001).Select(x => x.At).DefaultIfEmpty(len).Min();
            return (m.At, next);
        }
        return (0, len);
    }

    public bool IsBouncing => _st.Bounce >= 0;
    public double BounceProgress => Math.Max(0, _st.Bounce) * 100;
    public bool CanBounce => CanEdit && !IsBouncing;
    public bool HasBounced => _st.BounceFolder is not null && !IsBouncing;
    public string BouncedText => _st.BounceFiles is { Length: > 0 } f ? (f.Length == 1 ? f[0] : $"{f.Length} files") + " in " + _st.BounceFolder : "";

    public string BounceInfo
    {
        get
        {
            if (_session is not { } s) return "";
            var (from, to) = BouncePart();
            var secs = Math.Max(0, to - from);
            var anySolo = StudioGroups.AnySolo(s);
            var files = WhatKey switch
            {
                "tracks" => s.Tracks.Count(t => StudioGroups.Heard(s, t, anySolo)),
                "folders" => s.Tracks.Where(t => StudioGroups.Heard(s, t, anySolo)).Select(t => t.Folder ?? "t:" + t.Id).Distinct().Count(),
                "aligned" => s.Tracks.Count(t => t.Clips.Count > 0),
                _ => 1,
            };
            var channels = WhatKey == "aligned" ? 1 : 2;
            var key = (BounceFormat ?? BounceFormats[0]).Key;
            var mp3 = key.StartsWith("mp3", StringComparison.Ordinal) && WhatKey != "aligned";
            var bytes = mp3 && int.TryParse(key.AsSpan(4), out var kbps)
                ? secs * kbps * 125.0 * Math.Max(1, files)
                : secs * Rate * channels * (key == "float32" ? 4 : 3) * Math.Max(1, files);
            var loud = WhatKey is "mix" or "markers" && (BounceLoudness ?? BounceLoudnesses[0]).Key.Length > 0
                ? " The level is set to the target, never above −1 dB true peak."
                : WhatKey is "mix" or "markers" ? "" : " Stems keep the mix's levels (no loudness target).";
            var mix = WhatKey == "aligned" ? " No effects, track levels or pans: for mixing in another program." + (key.StartsWith("mp3", StringComparison.Ordinal) ? " Always WAV, so they line up." : "")
                : s.Mix is not null ? " Through Studio's own mix." : " The plain mix (track levels and pans).";
            return $"{Duration(secs)} · {(WhatKey == "markers" ? "a file per marker" : files == 1 ? "1 file" : $"{files} files")} · about {Size(bytes)}.{mix}{loud}";
        }
    }

    private static string Size(double bytes) => bytes >= 1e9 ? $"{bytes / 1e9:0.0} GB" : $"{Math.Max(1, bytes / 1e6):0} MB";

    [RelayCommand]
    private void Bounce()
    {
        if (!CanBounce) return;
        var (from, to) = BouncePart();
        var d = new Dictionary<string, string>
        {
            ["what"] = WhatKey,
            ["format"] = (BounceFormat ?? BounceFormats[0]).Key,
            ["target"] = WhatKey is "mix" or "markers" ? (BounceLoudness ?? BounceLoudnesses[0]).Key : "",
        };
        if (BounceStretch || BounceMarker is not null)
        {
            d["from"] = S(from);
            d["to"] = S(to);
        }
        Send("studio.bounce", d);
    }

    [RelayCommand] private void StopBounce() => Send("studio.bounce.cancel");

    [RelayCommand]
    private void OpenBounceFolder()
    {
        if (_st.BounceFolder is not { } dir || !Directory.Exists(dir)) return;
        try
        {
            if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        }
        catch (Exception) { }
    }

    private void RaiseBounce()
    {
        foreach (var p in new[]
                 {
                     nameof(IsBouncing), nameof(BounceProgress), nameof(CanBounce), nameof(HasBounced), nameof(BouncedText), nameof(BounceInfo),
                 })
            OnPropertyChanged(p);
    }
}
