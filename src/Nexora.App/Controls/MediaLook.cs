using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Nexora.Core.Model;
using SkiaSharp;

namespace Nexora.App.Controls;

/// <summary>Applies a media file's crop, turn and colour (set in the media inspector) when it is drawn.</summary>
public static class MediaLook
{
    private static readonly Dictionary<string, Bitmap?> Cache = new();
    private static readonly Queue<string> Order = new();

    /// <summary>
    /// Wraps a picture or video (sized to the screen) so it is turned, flipped and cropped. Cropping zooms in on the
    /// part left over, without stretching it.
    /// </summary>
    public static Control Frame(Control content, MediaAdjust? adjust, double w, double h)
    {
        if (adjust is not { IsNone: false } a) return content;
        var turned = a.Rotate is 90 or 270;
        content.Width = turned ? h : w;
        content.Height = turned ? w : h;
        var inner = new Panel { Width = w, Height = h, Children = { content } };
        content.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
        content.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        var group = new TransformGroup();
        if (a.FlipH) group.Children.Add(new ScaleTransform(-1, 1));
        if (a.Rotate != 0) group.Children.Add(new RotateTransform(a.Rotate));
        if (turned)
        {
            // A turned picture is fitted to the screen again: it was laid out as tall as the screen is wide.
            var fit = Math.Min(w / h, h / w);
            group.Children.Add(new ScaleTransform(fit, fit));
        }
        content.RenderTransformOrigin = RelativePoint.Center;
        content.RenderTransform = group;
        if (!a.HasCrop) return new Panel { Width = w, Height = h, ClipToBounds = true, Children = { inner } };
        double keepW = 1 - (a.CropLeft + a.CropRight) / 100, keepH = 1 - (a.CropTop + a.CropBottom) / 100;
        var s = Math.Min(1 / keepW, 1 / keepH);
        var cx = a.CropLeft / 100 + keepW / 2;
        var cy = a.CropTop / 100 + keepH / 2;
        inner.RenderTransformOrigin = RelativePoint.Center;
        inner.RenderTransform = new TransformGroup
        {
            Children = { new ScaleTransform(s, s), new TranslateTransform((0.5 - cx) * w * s, (0.5 - cy) * h * s) },
        };
        return new Panel { Width = w, Height = h, ClipToBounds = true, Children = { inner } };
    }

    /// <summary>The picture with its colour changed (kept for the last few pictures), or null to use it as it is.</summary>
    public static Bitmap? Coloured(string path, MediaAdjust? adjust)
    {
        if (adjust is not { HasColour: true } a) return null;
        var key = $"{path}|{a.Brightness}|{a.Contrast}|{a.Saturation}";
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var hit)) return hit;
        }
        Bitmap? made = null;
        try
        {
            using var src = SKBitmap.Decode(path);
            if (src is not null)
            {
                var scale = Math.Min(1.0, 1920.0 / Math.Max(src.Width, 1));
                var info = new SKImageInfo(Math.Max(1, (int)(src.Width * scale)), Math.Max(1, (int)(src.Height * scale)), SKColorType.Bgra8888, SKAlphaType.Premul);
                using var surface = SKSurface.Create(info);
                using var paint = new SKPaint { ColorFilter = SKColorFilter.CreateColorMatrix(a.ColourMatrix()), FilterQuality = SKFilterQuality.High };
                surface.Canvas.Clear(SKColors.Transparent);
                surface.Canvas.DrawBitmap(src, new SKRect(0, 0, info.Width, info.Height), paint);
                using var img = surface.Snapshot();
                using var data = img.Encode(SKEncodedImageFormat.Png, 100);
                using var ms = new MemoryStream(data.ToArray());
                made = new Bitmap(ms);
            }
        }
        catch (Exception) { made = null; }
        lock (Cache)
        {
            Cache[key] = made;
            Order.Enqueue(key);
            while (Order.Count > 12) Cache.Remove(Order.Dequeue());
        }
        return made;
    }
}

/// <summary>A preview picture shown with a media file's crop, turn and colour, redrawn as they change.</summary>
public sealed class AdjustedPicture : Decorator
{
    public static readonly StyledProperty<Bitmap?> SourceProperty = AvaloniaProperty.Register<AdjustedPicture, Bitmap?>(nameof(Source));
    public static readonly StyledProperty<string?> SourcePathProperty = AvaloniaProperty.Register<AdjustedPicture, string?>(nameof(SourcePath));
    public static readonly StyledProperty<MediaAdjust?> AdjustProperty = AvaloniaProperty.Register<AdjustedPicture, MediaAdjust?>(nameof(Adjust));

    public Bitmap? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public string? SourcePath { get => GetValue(SourcePathProperty); set => SetValue(SourcePathProperty, value); }
    public MediaAdjust? Adjust { get => GetValue(AdjustProperty); set => SetValue(AdjustProperty, value); }

    static AdjustedPicture()
    {
        SourceProperty.Changed.AddClassHandler<AdjustedPicture>((p, _) => p.Rebuild());
        SourcePathProperty.Changed.AddClassHandler<AdjustedPicture>((p, _) => p.Rebuild());
        AdjustProperty.Changed.AddClassHandler<AdjustedPicture>((p, _) => p.Rebuild());
    }

    private void Rebuild()
    {
        const double w = 320, h = 180;
        var src = (SourcePath is { } path ? MediaLook.Coloured(path, Adjust) : null) ?? Source;
        Child = src is null ? null : new Viewbox
        {
            Stretch = Stretch.Uniform,
            Child = MediaLook.Frame(new Image { Source = src, Stretch = Stretch.Uniform, Width = w, Height = h }, Adjust, w, h),
        };
    }
}
