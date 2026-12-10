using System.Text.RegularExpressions;

namespace Nexora.Core.Model;

/// <summary>What a breaker does when its video reaches the end, while it waits for the next thing to be sent.</summary>
public enum BreakerEnd
{
    /// <summary>Starts again from the beginning, over and over.</summary>
    Loop,
    /// <summary>Plays once and stays on its last picture.</summary>
    Hold,
    /// <summary>Plays the start once, then loops from <see cref="BreakerInfo.LoopFrom"/> to the end.</summary>
    IntroThenLoop,
}

/// <summary>
/// A breaker: a video (made in After Effects, for example) the Live Output operator clicks to cover a screen instead
/// of fading to black. It stays up until the operator sends the next thing to that screen. A breaker with see-through
/// parts can also be a screen's transition (a stinger): it plays over the change, and the change happens underneath
/// at <see cref="CoverAt"/>, while the breaker covers the screen.
/// </summary>
public sealed partial record BreakerInfo(
    string Id,
    string Name,
    /// <summary>The video in the media bin.</summary>
    string File,
    string Colour = BreakerInfo.DefaultColour,
    BreakerEnd End = BreakerEnd.Loop,
    /// <summary>For <see cref="BreakerEnd.IntroThenLoop"/>: where the loop starts, in seconds.</summary>
    double LoopFrom = 0,
    bool Sound = true,
    int Volume = 100,
    /// <summary>The Live Output PC's sound output (null: the default one).</summary>
    string? AudioDevice = null,
    int FadeInMs = 300,
    int FadeOutMs = 400,
    /// <summary>As a transition: the second at which it covers the screen, so the change happens then (0: halfway).</summary>
    double CoverAt = 0)
{
    public const string DefaultColour = "#E2BE76";
    public const int MaxBreakers = 60;

    /// <summary>The colour tags offered in the editor: the app's gold plus a few calm ones that read on dark grey.</summary>
    public static IReadOnlyList<string> Colours { get; } = ["#E2BE76", "#5AA9F0", "#3DD68C", "#FF5A5F", "#B48CF2", "#F0B44C", "#4CC9C0", "#A4A7AE"];

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColour();

    public BreakerInfo Clamped() => this with
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "Breaker" : Name.Trim().Length > 60 ? Name.Trim()[..60] : Name.Trim(),
        Colour = HexColour().IsMatch(Colour ?? "") ? Colour! : DefaultColour,
        LoopFrom = Math.Clamp(double.IsFinite(LoopFrom) ? LoopFrom : 0, 0, 36_000),
        Volume = Math.Clamp(Volume, 0, 125),
        AudioDevice = string.IsNullOrWhiteSpace(AudioDevice) ? null : AudioDevice.Length > 200 ? AudioDevice[..200] : AudioDevice,
        FadeInMs = Math.Clamp(FadeInMs, 0, 5000),
        FadeOutMs = Math.Clamp(FadeOutMs, 0, 5000),
        CoverAt = Math.Clamp(double.IsFinite(CoverAt) ? CoverAt : 0, 0, 60),
    };

    public static string EndText(BreakerEnd e) => e switch
    {
        BreakerEnd.Loop => "Loop until the next send",
        BreakerEnd.Hold => "Play once, then hold the last picture",
        _ => "Play the start once, then loop the rest",
    };

    /// <summary>When the change happens under it as a transition, in seconds from its start.</summary>
    public double CoverSeconds(double duration)
    {
        if (CoverAt > 0) return duration > 0 ? Math.Min(CoverAt, duration) : CoverAt;
        return duration > 0 ? duration / 2 : 0.5;
    }
}

/// <summary>A breaker on a screen (or armed as its transition), with its video's details from the media bin.</summary>
public sealed record BreakerShow(BreakerInfo Breaker, MediaInfo Media, DateTime StartedUtc, long Id)
{
    /// <summary>True when the video has see-through parts, so whatever is underneath shows through.</summary>
    public bool SeeThrough => Media.AlphaFile is not null;

    /// <summary>The file to play: the packed see-through copy when there is one.</summary>
    public string PlayFile => Media.AlphaFile ?? Media.File;
}
