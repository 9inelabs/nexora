using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Nexora.Core.Model;

namespace Nexora.Core.Online;

/// <summary>A service type in Planning Center Services ("Sunday Morning", "Youth").</summary>
public sealed record PcoServiceType(string Id, string Name);

/// <summary>A plan: one service on one date.</summary>
public sealed record PcoPlan(string Id, string Title, string Dates);

/// <summary>One line of a plan, with its song and arrangement when it is a song.</summary>
public sealed record PcoItem(
    string Id, string Kind, string Title, string Description = "",
    string? SongId = null, string SongTitle = "", string Author = "", string Copyright = "", string Ccli = "",
    string ArrangementName = "", string Lyrics = "", IReadOnlyList<string>? Sequence = null);

/// <summary>The Planning Center sign-in kept on the Live Output PC (a personal access token: application id and secret).</summary>
public sealed record PcoCredentials(string AppId, string Secret)
{
    public bool IsSet => AppId.Length > 0 && Secret.Length > 0;
    /// <summary>Enough of the id to recognise it, never the secret.</summary>
    public string Hint => AppId.Length <= 6 ? AppId : AppId[..6] + "…";
}

/// <summary>
/// Reads Planning Center Services (api.planningcenteronline.com, JSON:API) with a personal access token.
/// Only reads: NEXORA never changes anything in Planning Center.
/// </summary>
public sealed class PlanningCenterClient : IDisposable
{
    public const string BaseUrl = "https://api.planningcenteronline.com/services/v2/";
    private readonly HttpClient _http;

    public PlanningCenterClient(PcoCredentials credentials, HttpMessageHandler? handler = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.BaseAddress = new Uri(BaseUrl);
        _http.Timeout = TimeSpan.FromSeconds(20);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{credentials.AppId}:{credentials.Secret}")));
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("NEXORA-church-presentation");
    }

    public async Task<IReadOnlyList<PcoServiceType>> ServiceTypesAsync(CancellationToken ct = default) =>
        ParseServiceTypes(await GetAsync("service_types?per_page=50&order=sequence", ct));

    /// <summary>The next plans of a service type, soonest first.</summary>
    public async Task<IReadOnlyList<PcoPlan>> PlansAsync(string typeId, CancellationToken ct = default) =>
        ParsePlans(await GetAsync($"service_types/{Uri.EscapeDataString(typeId)}/plans?filter=future&order=sort_date&per_page=12", ct));

    public async Task<IReadOnlyList<PcoItem>> ItemsAsync(string typeId, string planId, CancellationToken ct = default) =>
        ParseItems(await GetAsync($"service_types/{Uri.EscapeDataString(typeId)}/plans/{Uri.EscapeDataString(planId)}/items?include=song,arrangement&per_page=100", ct));

    private async Task<string> GetAsync(string path, CancellationToken ct)
    {
        using var r = await _http.GetAsync(path, ct);
        if (r.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            throw new PlanningCenterException("Planning Center did not accept the application ID and secret. Make a new personal access token and enter it again.");
        if (r.StatusCode == System.Net.HttpStatusCode.Forbidden)
            throw new PlanningCenterException("That Planning Center account cannot see Services plans.");
        if ((int)r.StatusCode == 429)
            throw new PlanningCenterException("Planning Center asked us to slow down. Try again in a minute.");
        if (!r.IsSuccessStatusCode)
            throw new PlanningCenterException($"Planning Center answered {(int)r.StatusCode}. Try again later.");
        return await r.Content.ReadAsStringAsync(ct);
    }

    public void Dispose() => _http.Dispose();

    // ---------------- JSON:API ----------------

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.String ? v.GetString() ?? "" :
        e.TryGetProperty(name, out var n) && n.ValueKind is JsonValueKind.Number ? n.ToString() : "";

    private static JsonElement Attrs(JsonElement item) => item.TryGetProperty("attributes", out var a) ? a : default;

    private static string? RelId(JsonElement item, string rel) =>
        item.TryGetProperty("relationships", out var rels) && rels.TryGetProperty(rel, out var r)
        && r.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object ? Str(d, "id") : null;

    public static IReadOnlyList<PcoServiceType> ParseServiceTypes(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("data").EnumerateArray()
            .Select(t => new PcoServiceType(Str(t, "id"), Str(Attrs(t), "name"))).Where(t => t.Id.Length > 0).ToList();
    }

    public static IReadOnlyList<PcoPlan> ParsePlans(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("data").EnumerateArray().Select(p =>
        {
            var a = Attrs(p);
            return new PcoPlan(Str(p, "id"), Str(a, "title"), Str(a, "dates"));
        }).Where(p => p.Id.Length > 0).ToList();
    }

    public static IReadOnlyList<PcoItem> ParseItems(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var songs = new Dictionary<string, JsonElement>();
        var arrangements = new Dictionary<string, JsonElement>();
        if (doc.RootElement.TryGetProperty("included", out var inc))
            foreach (var x in inc.EnumerateArray())
            {
                var type = Str(x, "type");
                if (type == "Song") songs[Str(x, "id")] = Attrs(x).Clone();
                else if (type == "Arrangement") arrangements[Str(x, "id")] = Attrs(x).Clone();
            }
        var list = new List<PcoItem>();
        foreach (var it in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            var a = Attrs(it);
            var item = new PcoItem(Str(it, "id"), Str(a, "item_type"), Str(a, "title").Trim(), Str(a, "description").Trim());
            if (RelId(it, "song") is { Length: > 0 } sid && songs.TryGetValue(sid, out var s))
            {
                item = item with
                {
                    SongId = sid, SongTitle = Str(s, "title").Trim(), Author = Str(s, "author").Trim(),
                    Copyright = Str(s, "copyright").Trim(), Ccli = Str(s, "ccli_number").Trim(),
                };
            }
            if (RelId(it, "arrangement") is { Length: > 0 } aid && arrangements.TryGetValue(aid, out var ar))
            {
                var seq = ar.ValueKind == JsonValueKind.Object && ar.TryGetProperty("sequence", out var sq) && sq.ValueKind == JsonValueKind.Array
                    ? sq.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList() : null;
                item = item with { ArrangementName = Str(ar, "name").Trim(), Lyrics = Str(ar, "lyrics"), Sequence = seq };
            }
            list.Add(item);
        }
        return list;
    }
}

public sealed class PlanningCenterException(string message) : Exception(message);

/// <summary>Turns a Planning Center plan into a NEXORA service order, finding (or adding) its songs.</summary>
public static class PlanImport
{
    public sealed record Result(ServiceOrder Order, IReadOnlyList<Song> NewSongs, IReadOnlyList<string> Notes);

    public static Result Build(string name, IReadOnlyList<PcoItem> items, IReadOnlyList<Song> library, IReadOnlyList<MediaInfo> bin)
    {
        var byCcli = library.Where(s => s.Ccli.Length > 0).GroupBy(s => s.Ccli).ToDictionary(g => g.Key, g => g.First());
        var byTitle = library.GroupBy(s => Norm(s.Title)).ToDictionary(g => g.Key, g => g.First());
        var newSongs = new List<Song>();
        var notes = new List<string>();
        var order = new List<ServiceItem>();
        var n = 0;
        string NextId() => "pco" + (++n).ToString("000") + Guid.NewGuid().ToString("N")[..6];

        foreach (var it in items)
        {
            switch (it.Kind)
            {
                case "header":
                    order.Add(new ServiceItem(NextId(), ServiceItemKind.Heading, it.Title.Length > 0 ? it.Title : "Section"));
                    break;
                case "song":
                    var title = it.SongTitle.Length > 0 ? it.SongTitle : it.Title;
                    var song = (it.Ccli.Length > 0 ? byCcli.GetValueOrDefault(it.Ccli) : null) ?? byTitle.GetValueOrDefault(Norm(title));
                    if (song is null && FromLyrics(it, title) is { } made)
                    {
                        song = made;
                        newSongs.Add(made);
                        byTitle[Norm(made.Title)] = made;
                        if (made.Ccli.Length > 0) byCcli[made.Ccli] = made;
                    }
                    if (song is null)
                    {
                        notes.Add($"\"{title}\" is not in the song library and Planning Center has no words for it. Add it in Song Lyrics.");
                        order.Add(new ServiceItem(NextId(), ServiceItemKind.Heading, title + " (missing song)"));
                        break;
                    }
                    var arr = it.ArrangementName.Length > 0 && song.Arrangements.Any(a => a.Name.Equals(it.ArrangementName, StringComparison.OrdinalIgnoreCase))
                        ? it.ArrangementName : null;
                    order.Add(new ServiceItem(NextId(), ServiceItemKind.Song, song.Title, song.Id, arr, Note(it)));
                    break;
                case "media":
                    var media = bin.FirstOrDefault(m => Norm(m.Title) == Norm(it.Title));
                    order.Add(media is not null
                        ? new ServiceItem(NextId(), ServiceItemKind.Media, media.Title, media.File, Note: Note(it))
                        : new ServiceItem(NextId(), ServiceItemKind.Heading, it.Title + " (media: add the file to the media bin)"));
                    break;
                default:
                    if (it.Title.Length == 0) break;
                    // A reading ("Scripture: John 3:16-18", "Reading — Psalm 23") goes in as Scripture.
                    var reference = ReadingRef(it.Title) ?? ReadingRef(it.Description);
                    order.Add(reference is not null
                        ? new ServiceItem(NextId(), ServiceItemKind.Scripture, reference, reference, Note: Note(it))
                        : new ServiceItem(NextId(), ServiceItemKind.Heading, it.Title, Note: Note(it)));
                    break;
            }
            if (order.Count >= ServiceOrder.MaxItems) break;
        }
        return new Result(new ServiceOrder(name.Length > 0 ? name : "Planning Center plan", order).Clamped(), newSongs, notes);
    }

    private static string? Note(PcoItem it) => it.Description.Length is > 0 and <= 300 ? it.Description : null;

    private static string Norm(string s) => new string(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static readonly System.Text.RegularExpressions.Regex RefPattern = new(
        @"\b((?:[1-3]\s?)?[A-Z][a-z]+(?:\s(?:of\s)?[A-Z][a-z]+)?)\s+(\d{1,3})(?::(\d{1,3})(?:\s?[-–]\s?(\d{1,3}))?)?\b");

    /// <summary>A Bible reference in an item's title, when the item looks like a reading.</summary>
    public static string? ReadingRef(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var looksLikeReading = text.Contains("scripture", StringComparison.OrdinalIgnoreCase) || text.Contains("reading", StringComparison.OrdinalIgnoreCase)
                               || text.Contains("text:", StringComparison.OrdinalIgnoreCase);
        var m = RefPattern.Match(text);
        if (!m.Success || !m.Groups[3].Success) return null;
        return looksLikeReading || m.Index == 0 ? m.Value.Replace("–", "-") : null;
    }

    /// <summary>A new song from the words kept with the Planning Center arrangement.</summary>
    public static Song? FromLyrics(PcoItem it, string title)
    {
        if (it.Lyrics.Trim().Length == 0) return null;
        var parts = SongText.Split(it.Lyrics);
        if (parts.Count == 0) return null;
        var arrangements = new List<SongArrangement>();
        if (it.Sequence is { Count: > 0 } seq)
        {
            var order = seq.Select(x => SongText.LabelOf(x) ?? x).Where(x => parts.Any(p => p.Label.Equals(x, StringComparison.OrdinalIgnoreCase))).ToList();
            if (order.Count > 0) arrangements.Add(new SongArrangement(it.ArrangementName.Length > 0 ? it.ArrangementName : "Default", order));
        }
        return new Song
        {
            Id = "s-" + Guid.NewGuid().ToString("N")[..12],
            Title = title,
            Author = it.Author.Replace(" | ", ", ").Replace("|", ", "),
            Copyright = it.Copyright,
            Ccli = it.Ccli,
            Tags = "Planning Center",
            Parts = parts,
            Arrangements = arrangements,
            UpdatedUtc = DateTime.UtcNow,
        };
    }
}
