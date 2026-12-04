using System.Text.RegularExpressions;

namespace Nexora.Core.Model;

/// <summary>How the words (Scripture and lyrics) are drawn on one screen under a Look.</summary>
public enum TextLook
{
    /// <summary>The screen's own way: full on Audience, lower third on Stream.</summary>
    Normal,
    /// <summary>A lower third, over whatever is behind (lyrics along the bottom of the stream, for example).</summary>
    LowerThird,
    /// <summary>Full-screen words, even on the Stream screen.</summary>
    Full,
}

/// <summary>What one screen shows under a Look: the layers it leaves out, and how its words are drawn.</summary>
public sealed record LookScreen(string ScreenId, IReadOnlyList<Layer> Hidden, TextLook Text = TextLook.Normal)
{
    public bool Shows(Layer layer) => !Hidden.Contains(layer);
}

/// <summary>
/// A Look: for each screen, which layers it shows and how its words look. Switching Looks changes every screen
/// in one tap ("Worship": lyrics full on the wall, as a lower third on the stream; "Sermon": no lyrics on the stream).
/// </summary>
public sealed record Look(string Id, string Name, IReadOnlyList<LookScreen> Screens)
{
    public const string NormalId = "normal";
    public static Look Normal { get; } = new(NormalId, "Normal", []);

    public LookScreen For(string screenId) => Screens.FirstOrDefault(s => s.ScreenId == screenId) ?? new LookScreen(screenId, []);

    /// <summary>The layers a Look can switch off, in the order the editor shows them.</summary>
    public static IReadOnlyList<Layer> Switchable { get; } =
        [Layer.Camera, Layer.Media, Layer.Scripture, Layer.Lyrics, Layer.Overlays, Layer.Props, Layer.Messages];

    public static string LayerName(Layer l) => l switch
    {
        Layer.Camera => "Camera",
        Layer.Media => "Media",
        Layer.Scripture => "Scripture",
        Layer.Lyrics => "Lyrics",
        Layer.Overlays => "Lower thirds & notices",
        Layer.Props => "Props",
        Layer.Messages => "Messages",
        _ => l.ToString(),
    };
}

public enum PropPlace { TopRight, TopLeft, BottomRight, BottomLeft, Centre, Full }

/// <summary>
/// A prop: a picture from the media bin (a logo, a "Welcome" graphic, a frame) that sits over the slides
/// on its own layer, on any screen, until cleared.
/// </summary>
public sealed record PropInfo(string Id, string Name, string File, PropPlace Place = PropPlace.TopRight, int SizePercent = 18, int Opacity = 100)
{
    public static string PlaceText(PropPlace p) => p switch
    {
        PropPlace.TopRight => "Top right",
        PropPlace.TopLeft => "Top left",
        PropPlace.BottomRight => "Bottom right",
        PropPlace.BottomLeft => "Bottom left",
        PropPlace.Centre => "Centre",
        _ => "Whole screen",
    };
}

/// <summary>Where an audience message sits: a bar along the bottom or top, or a ticker scrolling along the bottom.</summary>
public enum MessagePlace { Bottom, Top, Ticker }

/// <summary>
/// An audience message, written once and used every week: "Parent of child {Number}, please come to the
/// nursery". Words in braces are filled in when it is shown. {clock} is the time now, {left} the time until it hides.
/// </summary>
public sealed partial record MessageTemplate(string Id, string Name, string Text, int ShowMinutes = 0, MessagePlace Place = MessagePlace.Bottom)
{
    public const string Clock = "clock";
    public const string Left = "left";

    [GeneratedRegex(@"\{([^{}\r\n]{1,40})\}")]
    private static partial Regex TokenRegex();

    /// <summary>The blanks to fill in, in order, without {clock} and {left}.</summary>
    public IReadOnlyList<string> Fields => TokenRegex().Matches(Text).Select(m => m.Groups[1].Value.Trim())
        .Where(f => f.Length > 0 && !f.Equals(Clock, StringComparison.OrdinalIgnoreCase) && !f.Equals(Left, StringComparison.OrdinalIgnoreCase))
        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The text with the blanks filled in ({clock} and {left} stay, the screens keep them running).</summary>
    public string Fill(IReadOnlyDictionary<string, string> values) => TokenRegex().Replace(Text, m =>
    {
        var key = m.Groups[1].Value.Trim();
        if (key.Equals(Clock, StringComparison.OrdinalIgnoreCase) || key.Equals(Left, StringComparison.OrdinalIgnoreCase)) return "{" + key.ToLowerInvariant() + "}";
        foreach (var (k, v) in values)
            if (k.Equals(key, StringComparison.OrdinalIgnoreCase)) return v.Trim();
        return "";
    });

    public MessageShow Show(IReadOnlyDictionary<string, string> values, DateTime utcNow, long id) =>
        new(Id, Fill(values), Place, ShowMinutes > 0 ? utcNow.AddMinutes(ShowMinutes) : null, id);
}

/// <summary>An audience message on screen.</summary>
public sealed record MessageShow(string TemplateId, string Text, MessagePlace Place, DateTime? UntilUtc, long Id)
{
    public bool Expired(DateTime utcNow) => UntilUtc is { } u && utcNow >= u;

    /// <summary>True when the words change by themselves ({clock} or {left}), so the screen redraws them each second.</summary>
    public bool Ticks => Text.Contains("{clock}") || Text.Contains("{left}");

    public string TextAt(DateTime utcNow)
    {
        var t = Text.Replace("{clock}", utcNow.ToLocalTime().ToString("h:mm tt"));
        if (t.Contains("{left}"))
        {
            var left = UntilUtc is { } u ? u - utcNow : TimeSpan.Zero;
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;
            t = t.Replace("{left}", left.TotalHours >= 1 ? left.ToString(@"h\:mm\:ss") : left.ToString(@"m\:ss"));
        }
        return t;
    }
}
