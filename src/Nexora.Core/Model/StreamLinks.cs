using System.Text.Json;

namespace Nexora.Core.Model;

/// <summary>What kind of stream link a URL is, and whether it is one NEXORA can pull.</summary>
public static class StreamLinks
{
    private static readonly string[] Schemes = ["http", "https", "rtmp", "rtmps", "rtsp", "rtsps", "srt", "udp", "rtp", "mms", "mmsh"];

    /// <summary>Endings that are already a stream the player opens itself (no page to read first).</summary>
    private static readonly string[] Direct = [".m3u8", ".m3u", ".mpd", ".mp4", ".m4v", ".mov", ".mkv", ".webm", ".ts", ".flv", ".mp3", ".aac", ".m4a", ".ogg", ".opus"];

    public static readonly IReadOnlyList<int> Heights = [0, 1080, 720, 480, 360];
    public static readonly IReadOnlyList<int> Buffers = [1000, 3000, 6000, 10000];

    /// <summary>Null when the link can be used; otherwise what is wrong with it, in plain words.</summary>
    public static string? Problem(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "Paste the stream link first.";
        url = url.Trim();
        if (url.Length > 2000) return "That link is too long.";
        if (url.Any(char.IsWhiteSpace)) return "A link has no spaces in it.";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host))
            return "That is not a link. Copy the whole address, starting with https://";
        if (!Schemes.Contains(u.Scheme.ToLowerInvariant()))
            return "NEXORA pulls https, HLS (.m3u8), RTMP, RTSP and SRT links.";
        return null;
    }

    /// <summary>
    /// True for a page (YouTube, Facebook, Vimeo, Twitch…) whose stream address must be read with yt-dlp first.
    /// False for an address the player opens as it is.
    /// </summary>
    public static bool NeedsReading(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u)) return false;
        if (u.Scheme is not ("http" or "https")) return false;
        var path = u.AbsolutePath.ToLowerInvariant();
        return !Direct.Any(path.EndsWith);
    }

    /// <summary>"YouTube", "Facebook", "HLS", "RTMP"… for the bin.</summary>
    public static string Describe(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u)) return "Link";
        var host = u.Host.ToLowerInvariant();
        if (host.EndsWith("youtube.com") || host == "youtu.be") return "YouTube";
        if (host.EndsWith("facebook.com") || host == "fb.watch") return "Facebook";
        if (host.EndsWith("vimeo.com")) return "Vimeo";
        if (host.EndsWith("twitch.tv")) return "Twitch";
        if (host.EndsWith("instagram.com")) return "Instagram";
        if (host.EndsWith("tiktok.com")) return "TikTok";
        var path = u.AbsolutePath.ToLowerInvariant();
        if (path.EndsWith(".m3u8") || path.EndsWith(".m3u")) return "HLS";
        if (path.EndsWith(".mpd")) return "DASH";
        return u.Scheme.ToLowerInvariant() switch
        {
            "rtmp" or "rtmps" => "RTMP",
            "rtsp" or "rtsps" => "RTSP",
            "srt" => "SRT",
            "udp" or "rtp" => "UDP",
            _ => NeedsReading(url) ? "Web page" : "Video link",
        };
    }

    public static string HeightText(int h) => h <= 0 ? "Best" : h + "p";

    public static string BufferText(int ms) => ms switch
    {
        <= 1000 => "Low delay (1 s)",
        <= 3000 => "Normal (3 s)",
        <= 6000 => "Smooth (6 s)",
        _ => "Weak internet (10 s)",
    };

    /// <summary>yt-dlp versions are dates: 2026.11.20 (sometimes with a fourth part).</summary>
    public static bool Newer(string? a, string? b)
    {
        if (a is null) return false;
        if (b is null) return true;
        return Version.TryParse(a, out var va) && Version.TryParse(b, out var vb) ? va > vb : string.CompareOrdinal(a, b) > 0;
    }

    /// <summary>The yt-dlp format choice: the best picture plus the best sound, else one stream with both.</summary>
    public static string Format(int maxHeight)
    {
        var h = maxHeight > 0 ? $"[height<={maxHeight}]" : "";
        return $"bv*{h}+ba/b{h}/bv*{h}/b";
    }

    /// <summary>yt-dlp's last ERROR line, in plainer words where we know it.</summary>
    public static string Explain(string text)
    {
        var line = LastLine(text);
        var low = line.ToLowerInvariant();
        if (low.Contains("is offline") || low.Contains("not currently live") || low.Contains("will begin") || low.Contains("premieres in") || low.Contains("live event will"))
            return "The stream is not live yet.";
        if (low.Contains("private video") || low.Contains("sign in") || low.Contains("login") || low.Contains("members-only"))
            return "This stream needs a sign-in, so it cannot be pulled. Ask HQ for a public or unlisted link.";
        if (low.Contains("unable to download") || low.Contains("proxyerror") || low.Contains("connection refused") || low.Contains("getaddrinfo") || low.Contains("timed out") || low.Contains("network is unreachable"))
            return "The Live Output PC cannot reach the internet (or the site).";
        if (low.Contains("unsupported url")) return "This link is not one yt-dlp can read. Use the stream's .m3u8 address instead.";
        if (low.Contains("requested format is not available")) return "No stream at that quality: choose Best.";
        return line.Length == 0 ? "The link could not be read." : "The link could not be read: " + (line.StartsWith("ERROR:") ? line[6..].Trim() : line);
    }

    public static string LastLine(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.LastOrDefault(l => l.StartsWith("ERROR")) ?? lines.LastOrDefault() ?? "";
    }

    /// <summary>What yt-dlp read from a page: the picture address, a separate sound address, and the headers the site wants.</summary>
    public sealed record ReadLink(string Video, string? Audio, string? UserAgent, string? Referer, string Detail);

    /// <summary>
    /// Reads yt-dlp's JSON (-j) for the chosen format. YouTube hands out addresses that only answer the same
    /// browser identity yt-dlp used to ask for them, so the player must send the same User-Agent and Referer:
    /// without them the address can refuse the player and the stream never shows.
    /// </summary>
    public static ReadLink? ParseInfo(string json)
    {
        foreach (var line in json.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!line.StartsWith('{')) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                string? video = null, audio = null;
                var headers = root;
                var detail = new List<string>();
                if (root.TryGetProperty("requested_formats", out var parts) && parts.ValueKind == JsonValueKind.Array && parts.GetArrayLength() > 0)
                {
                    foreach (var f in parts.EnumerateArray())
                    {
                        var url = Str(f, "url");
                        if (url is null) continue;
                        var hasVideo = Str(f, "vcodec") is not ("none" or null);
                        if (hasVideo && video is null) { video = url; headers = f; }
                        else if (!hasVideo && audio is null) audio = url;
                        else if (video is null) { video = url; headers = f; }
                        detail.Add(Describe(f));
                    }
                }
                else
                {
                    video = Str(root, "url");
                    detail.Add(Describe(root));
                }
                if (video is null) continue;
                string? ua = null, referer = null;
                if (headers.TryGetProperty("http_headers", out var h) && h.ValueKind == JsonValueKind.Object)
                {
                    ua = Str(h, "User-Agent");
                    referer = Str(h, "Referer");
                }
                if (ua is null && root.TryGetProperty("http_headers", out var rh) && rh.ValueKind == JsonValueKind.Object)
                {
                    ua = Str(rh, "User-Agent");
                    referer ??= Str(rh, "Referer");
                }
                var live = root.TryGetProperty("is_live", out var il) && il.ValueKind == JsonValueKind.True;
                return new ReadLink(video, audio, ua, referer, (live ? "live, " : "") + string.Join(" + ", detail));
            }
            catch (JsonException) { }
        }
        return null;
    }

    private static string Describe(JsonElement f)
    {
        var id = Str(f, "format_id") ?? "?";
        var proto = Str(f, "protocol") ?? "?";
        var h = f.TryGetProperty("height", out var he) && he.ValueKind == JsonValueKind.Number ? he.GetInt32() + "p " : "";
        return $"{id} ({h}{proto})";
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
}
