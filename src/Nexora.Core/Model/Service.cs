namespace Nexora.Core.Model;

/// <summary>What a line in the service order is: which section shows it.</summary>
public enum ServiceItemKind { Heading, Song, Scripture, Media, Announcement }

/// <summary>
/// One line of the service order. <see cref="Ref"/> points at the thing to show: a song id, a Bible
/// reference ("John 3:16-18"), a media file name or an announcement id. Headings ("Welcome", "Sermon") have none.
/// </summary>
public sealed record ServiceItem(string Id, ServiceItemKind Kind, string Title, string? Ref = null, string? Arrangement = null, string? Note = null)
{
    public SectionKind? Section => Kind switch
    {
        ServiceItemKind.Song => SectionKind.Lyrics,
        ServiceItemKind.Scripture => SectionKind.Scripture,
        ServiceItemKind.Media => SectionKind.Media,
        ServiceItemKind.Announcement => SectionKind.Announcements,
        _ => null,
    };

    public static string KindName(ServiceItemKind k) => k switch
    {
        ServiceItemKind.Song => "Song",
        ServiceItemKind.Scripture => "Scripture",
        ServiceItemKind.Media => "Media",
        ServiceItemKind.Announcement => "Announcement",
        _ => "Heading",
    };

    public ServiceItem Clamped() => this with
    {
        Title = Cut(Title, 120),
        Ref = Ref is null ? null : Cut(Ref, 200),
        Arrangement = Arrangement is null ? null : Cut(Arrangement, 60),
        Note = Note is null ? null : Cut(Note, 300),
    };

    private static string Cut(string s, int n) => s.Length > n ? s[..n] : s;
}

/// <summary>
/// The order of service, shared by every PC: songs, readings, media and announcements in the order they happen.
/// <see cref="CurrentId"/> is where the service is now; moving it loads that item on the PCs that run its section.
/// </summary>
public sealed record ServiceOrder(string Name, IReadOnlyList<ServiceItem> Items, string? CurrentId = null)
{
    public const int MaxItems = 150;

    public static ServiceOrder Empty { get; } = new("Today's service", []);

    public int CurrentIndex => CurrentId is null ? -1 : Items.ToList().FindIndex(i => i.Id == CurrentId);
    public ServiceItem? Current => CurrentIndex is >= 0 and var i ? Items[i] : null;

    /// <summary>The next (or previous) item that shows something, skipping headings. Null at either end.</summary>
    public ServiceItem? Step(int by)
    {
        var i = CurrentIndex;
        for (var j = i + by; j >= 0 && j < Items.Count; j += by)
            if (Items[j].Kind != ServiceItemKind.Heading) return Items[j];
        return null;
    }

    public ServiceItem? Next => Step(1);

    /// <summary>Safe to store: a sane name, at most <see cref="MaxItems"/> items with unique ids, and a current item that exists.</summary>
    public ServiceOrder Clamped()
    {
        var seen = new HashSet<string>();
        var items = Items.Where(i => i.Id.Length is > 0 and <= 64 && seen.Add(i.Id)).Take(MaxItems).Select(i => i.Clamped()).ToList();
        var name = string.IsNullOrWhiteSpace(Name) ? Empty.Name : Name.Trim();
        return new ServiceOrder(name.Length > 80 ? name[..80] : name, items, items.Any(i => i.Id == CurrentId) ? CurrentId : null);
    }
}

/// <summary>Colour, crop and turn for one file in the media bin. All zero: shown as it is.</summary>
public sealed record MediaAdjust(
    int Rotate = 0,
    /// <summary>Parts of the picture cut away on each side, in percent (0 to 40).</summary>
    double CropLeft = 0, double CropTop = 0, double CropRight = 0, double CropBottom = 0,
    /// <summary>-100 to 100; 0 is unchanged.</summary>
    int Brightness = 0, int Contrast = 0, int Saturation = 0,
    bool FlipH = false)
{
    public bool IsNone => this == new MediaAdjust();
    public bool HasCrop => CropLeft + CropTop + CropRight + CropBottom > 0;
    public bool HasColour => Brightness != 0 || Contrast != 0 || Saturation != 0;

    public MediaAdjust Clamped() => new(
        ((Rotate % 360) + 360) % 360 / 90 * 90,
        Math.Clamp(CropLeft, 0, 40), Math.Clamp(CropTop, 0, 40), Math.Clamp(CropRight, 0, 40), Math.Clamp(CropBottom, 0, 40),
        Math.Clamp(Brightness, -100, 100), Math.Clamp(Contrast, -100, 100), Math.Clamp(Saturation, -100, 100), FlipH);

    /// <summary>VLC's adjust filter: brightness and contrast 0..2 (1 unchanged), saturation 0..3 (1 unchanged).</summary>
    public (float Brightness, float Contrast, float Saturation) Vlc() =>
        (1 + Brightness / 100f, 1 + Contrast / 100f, Saturation < 0 ? 1 + Saturation / 100f : 1 + Saturation / 50f);

    /// <summary>
    /// A 4x5 colour matrix (row-major, offsets in 0..1) for pictures: brightness adds, contrast scales around mid-grey,
    /// saturation blends with the grey of each pixel.
    /// </summary>
    public float[] ColourMatrix()
    {
        var b = Brightness / 100f * 0.5f;
        var c = 1 + Contrast / 100f;
        var s = Saturation < 0 ? 1 + Saturation / 100f : 1 + Saturation / 50f;
        const float lr = 0.2126f, lg = 0.7152f, lb = 0.0722f;
        float sr = (1 - s) * lr, sg = (1 - s) * lg, sb = (1 - s) * lb;
        var off = b + 0.5f * (1 - c);
        return
        [
            c * (sr + s), c * sg, c * sb, 0, off,
            c * sr, c * (sg + s), c * sb, 0, off,
            c * sr, c * sg, c * (sb + s), 0, off,
            0, 0, 0, 1, 0,
        ];
    }
}
