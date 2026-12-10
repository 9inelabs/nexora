namespace Nexora.Core.Model;

/// <summary>
/// See-through video. After Effects exports keep their mask in formats few players decode smoothly, so NEXORA makes a
/// plain H.264 copy twice as wide (the picture on the left, its mask on the right, white = solid) and puts the two
/// halves back together as it draws.
/// </summary>
public static class SeeThrough
{
    /// <summary>
    /// True for a picture format with see-through parts: ProRes 4444 (yuva…), QuickTime Animation and PNG video
    /// (argb, rgba…), and WebM whose VP8/VP9 carries its mask on the side (alpha_mode = 1).
    /// </summary>
    public static bool HasAlpha(string? pixFmt, bool alphaTag)
    {
        if (alphaTag) return true;
        if (string.IsNullOrEmpty(pixFmt)) return false;
        var f = pixFmt.ToLowerInvariant();
        return f.StartsWith("yuva") || f.StartsWith("gbrap") || f.StartsWith("ya") || f.Contains("argb") || f.Contains("rgba") || f.Contains("bgra") || f.Contains("abgr");
    }

    /// <summary>The name of the packed see-through copy of a video.</summary>
    public static string PackedName(string file) => Path.GetFileNameWithoutExtension(file) + ".alpha.mp4";

    /// <summary>The ffmpeg arguments that make the packed copy (with the sound, if any).</summary>
    public static List<string> PackArgs(string source, string target, string? codec)
    {
        var args = new List<string> { "-v", "error", "-y" };
        // ffmpeg's own VP8/VP9 decoder drops the mask: libvpx keeps it.
        if (codec is "vp9") args.AddRange(["-c:v", "libvpx-vp9"]);
        else if (codec is "vp8") args.AddRange(["-c:v", "libvpx"]);
        args.AddRange(["-i", source,
            "-filter_complex", "[0:v]scale='min(1920,trunc(iw/2)*2)':-2,format=rgba,split[c][a];[a]alphaextract[m];[c][m]hstack=inputs=2,format=yuv420p[v]",
            "-map", "[v]", "-map", "0:a?",
            "-c:v", "libx264", "-preset", "fast", "-crf", "16", "-g", "30", "-movflags", "+faststart",
            "-c:a", "aac", "-b:a", "192k", target]);
        return args;
    }

    /// <summary>
    /// Puts a packed BGRA frame back together: the left half's colour with the right half's brightness as its
    /// alpha, premultiplied (what the screen's drawing expects).
    /// </summary>
    public static void Unpack(ReadOnlySpan<byte> src, int srcStride, Span<byte> dst, int width, int height)
    {
        for (var y = 0; y < height; y++)
        {
            var row = src.Slice(y * srcStride, width * 8);
            var o = dst.Slice(y * width * 4, width * 4);
            var mask = row[(width * 4)..];
            for (var i = 0; i < width * 4; i += 4)
            {
                // The mask is grey: green keeps its brightness best through the video's colour squeeze.
                int a = mask[i + 1];
                if (a < 6) a = 0;
                else if (a > 249) a = 255;
                o[i] = (byte)(row[i] * a / 255);
                o[i + 1] = (byte)(row[i + 1] * a / 255);
                o[i + 2] = (byte)(row[i + 2] * a / 255);
                o[i + 3] = (byte)a;
            }
        }
    }
}
