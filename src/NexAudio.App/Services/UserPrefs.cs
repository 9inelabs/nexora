using System.Text.Json;
using Nexora.Core.Config;

namespace NexAudio.App.Services;

/// <summary>One of your own fader banks: a name and the strips on it, in order.</summary>
public sealed record UserBank(string Name, List<string> Strips);

/// <summary>What a utility fader moves: a strip's fader, or its send to one bus.</summary>
public sealed record UtilityTarget(string StripId, string? BusId = null);

/// <summary>
/// How one engineer likes the desk laid out on this PC: their fader banks, utility faders, text size, contrast
/// and meters. Kept per user, so two people on the same desk each get their own.
/// </summary>
public sealed record UserPrefs
{
    public const int MaxBanks = 8;
    public const int MaxBankStrips = 24;

    public List<string> FavouriteEffects { get; init; } = [];
    public List<string> RecentEffects { get; init; } = [];
    public List<UserBank> Banks { get; init; } = [];
    public UtilityTarget?[] Utility { get; init; } = [null, null];
    /// <summary>How big the whole desk is drawn: 0.7, 0.8, 0.9 (usual), 1, 1.15 or 1.3.</summary>
    public double TextScale { get; init; } = 0.9;
    /// <summary>Mixer strip width: "compact", "normal" or "wide".</summary>
    public string Density { get; init; } = "normal";
    /// <summary>
    /// 2 from the sizes above. Older files (with none) had 1 as their smallest size; those move to 0.9 once, so the
    /// desk is drawn a little smaller and everything fits.
    /// </summary>
    public int? SizeVersion { get; init; }
    public bool HighContrast { get; init; }
    /// <summary>How long a peak line stays: "off", "1", "3" (seconds) or "hold" (until cleared).</summary>
    public string PeakHold { get; init; } = "1";
    /// <summary>"fast", "medium" or "slow".</summary>
    public string Fall { get; init; } = "medium";

    public static readonly double[] Sizes = [0.7, 0.8, 0.9, 1, 1.15, 1.3];

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string FileFor(string userId)
    {
        var safe = new string(userId.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());
        if (safe.Length == 0) safe = "anyone";
        return Path.Combine(AppPaths.LocalDir, "users", safe + ".json");
    }

    public static UserPrefs Load(string userId)
    {
        try
        {
            var f = FileFor(userId);
            if (File.Exists(f)) return (JsonSerializer.Deserialize<UserPrefs>(File.ReadAllText(f), Json) ?? new UserPrefs()).Clean();
        }
        catch (Exception) { }
        return new UserPrefs();
    }

    public void Save(string userId)
    {
        try
        {
            var f = FileFor(userId);
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            File.WriteAllText(f + ".tmp", JsonSerializer.Serialize(Clean(), Json));
            File.Move(f + ".tmp", f, true);
        }
        catch (Exception ex) { AppLog.Write("NEX-Audio layout: " + ex.Message); }
    }

    /// <summary>Within the limits, whatever was in the file.</summary>
    public UserPrefs Clean()
    {
        var u = Utility is { Length: 2 } ? Utility : [Utility?.ElementAtOrDefault(0), Utility?.ElementAtOrDefault(1)];
        return this with
        {
            Banks = (Banks ?? []).Where(b => b is not null).Take(MaxBanks)
                .Select(b => new UserBank(string.IsNullOrWhiteSpace(b.Name) ? "My bank" : b.Name.Trim()[..Math.Min(b.Name.Trim().Length, 20)],
                    (b.Strips ?? []).Distinct().Take(MaxBankStrips).ToList())).ToList(),
            FavouriteEffects = (FavouriteEffects ?? []).Distinct().ToList(),
            RecentEffects = (RecentEffects ?? []).Distinct().Take(12).ToList(),
            Utility = u,
            TextScale = Sizes.MinBy(x => Math.Abs(x - (SizeVersion is null or < 2 && TextScale <= 1.05 ? 0.9 : TextScale))),
            SizeVersion = 2,
            Density = Density is "compact" or "normal" or "wide" ? Density : "normal",
            PeakHold = PeakHold is "off" or "1" or "3" or "hold" ? PeakHold : "1",
            Fall = Fall is "fast" or "medium" or "slow" ? Fall : "medium",
        };
    }
}
