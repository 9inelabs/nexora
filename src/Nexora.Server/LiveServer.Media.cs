using Microsoft.AspNetCore.Http;
using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.Server;

/// <summary>
/// Media &amp; Playback files over HTTP. Any PC with the Media role adds files to the Live Output PC (they are copied
/// there, so a network drop cannot stop a video), and every PC can fetch thumbnails and pictures for its previews.
/// </summary>
public sealed partial class LiveServer
{
    /// <summary>What the media bin takes: video, pictures (GIFs play as video) and sound.</summary>
    public static readonly IReadOnlyList<string> MediaVideo = [".mp4", ".mov", ".m4v", ".mkv", ".avi", ".wmv", ".webm", ".mpg", ".mpeg", ".ts", ".mts", ".flv", ".gif"];
    public static readonly IReadOnlyList<string> MediaPictures = [".png", ".jpg", ".jpeg", ".bmp", ".webp"];
    public static readonly IReadOnlyList<string> MediaSound = [".mp3", ".wav", ".m4a", ".aac", ".flac", ".ogg", ".wma", ".opus"];

    public static MediaKind? MediaKindOf(string name)
    {
        var ext = Path.GetExtension(name).ToLowerInvariant();
        if (MediaVideo.Contains(ext)) return MediaKind.Video;
        if (MediaPictures.Contains(ext)) return MediaKind.Image;
        if (MediaSound.Contains(ext)) return MediaKind.Audio;
        return null;
    }

    /// <summary>A file name that is safe on every PC, keeping the original name readable ("Welcome loop (2).mp4").</summary>
    public static string CleanMediaName(string name)
    {
        var ext = Path.GetExtension(name).ToLowerInvariant();
        var stem = Path.GetFileNameWithoutExtension(name);
        var clean = new string(stem.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '(' or ')' or '.' or ',' or '&' or '\'' ? c : '_').ToArray()).Trim(' ', '.');
        if (clean.Length == 0) clean = "media";
        if (clean.Length > 80) clean = clean[..80].Trim();
        return clean + ext;
    }

    private static bool SafeMediaName(string name) =>
        name.Length is > 0 and <= 140 && !name.StartsWith('.') && !name.Contains("..") && name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) < 0;

    private async Task<bool> HandleVideosAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path.Value ?? "";
        if (!path.StartsWith(Wire.VideosPath + "/") || _options.VideosDir is not { } dir) return false;
        var name = Uri.UnescapeDataString(path[(Wire.VideosPath.Length + 1)..]);
        if (!SafeMediaName(name))
        {
            ctx.Response.StatusCode = 404;
            return true;
        }

        if (HttpMethods.IsGet(ctx.Request.Method))
        {
            if (ctx.Request.Headers[Wire.CodeHeader].ToString().Trim() != _options.PairingCode().Trim())
            {
                ctx.Response.StatusCode = 403;
                return true;
            }
            var file = Path.Combine(dir, name);
            if (!File.Exists(file))
            {
                ctx.Response.StatusCode = 404;
                return true;
            }
            ctx.Response.ContentType = "application/octet-stream";
            await ctx.Response.SendFileAsync(file);
            return true;
        }

        if (!HttpMethods.IsPost(ctx.Request.Method))
        {
            ctx.Response.StatusCode = 405;
            return true;
        }
        var token = ctx.Request.Headers[Wire.TokenHeader].ToString();
        var user = _tokens.TryGetValue(token, out var uid) ? _store.User(uid) : null;
        if (user is null || !MayPlayMedia(user))
        {
            ctx.Response.StatusCode = 403;
            await ctx.Response.WriteAsync("Your role cannot add media.");
            return true;
        }
        if (MediaKindOf(name) is null)
        {
            ctx.Response.StatusCode = 400;
            await ctx.Response.WriteAsync("That kind of file is not supported.");
            return true;
        }
        if (ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = 20L * 1024 * 1024 * 1024;

        Directory.CreateDirectory(dir);
        var folder = ctx.Request.Query["folder"].ToString();
        var tmp = Path.Combine(dir, "." + Guid.NewGuid().ToString("N") + ".upload");
        try
        {
            await using (var fs = File.Create(tmp)) await ctx.Request.Body.CopyToAsync(fs, ctx.RequestAborted);
            var final = PlaceMedia(tmp, name, dir);
            var info = _options.CheckMedia is { } check ? await Task.Run(() => check(final)) : null;
            if (info is null)
            {
                ctx.Response.StatusCode = 500;
                await ctx.Response.WriteAsync("The file arrived but could not be checked.");
                return true;
            }
            info = info with { Folder = string.IsNullOrWhiteSpace(folder) ? null : Clip(folder.Trim(), 60) };
            AddMedia(info);
            _log.Write($"{user.Name} added {info.Title} to the media bin");
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync(System.Text.Json.JsonSerializer.Serialize(info, Wire.Options));
        }
        catch (OperationCanceledException) { }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
        return true;
    }

    /// <summary>Moves an upload to its name; the same name with different content gets " (2)", the same content keeps one copy.</summary>
    private static string PlaceMedia(string tmp, string name, string dir)
    {
        var clean = CleanMediaName(name);
        var stem = Path.GetFileNameWithoutExtension(clean);
        var ext = Path.GetExtension(clean);
        var size = new FileInfo(tmp).Length;
        var target = clean;
        for (var n = 2; File.Exists(Path.Combine(dir, target)); n++)
        {
            if (new FileInfo(Path.Combine(dir, target)).Length == size)
            {
                File.Delete(tmp);
                return target;
            }
            target = $"{stem} ({n}){ext}";
        }
        File.Move(tmp, Path.Combine(dir, target));
        return target;
    }
}
