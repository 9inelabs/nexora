using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Nexora.App.Controls;
using Nexora.Core.Model;
using Nexora.Core.Slides;
using SkiaSharp;

namespace Nexora.App.Services;

/// <summary>Presentations in and out of other programs: PowerPoint files (editable) and PDF.</summary>
public static class DeckFiles
{
    public static readonly string[] ImportPatterns = ["*.pptx", "*.ppsx", "*.potx"];

    /// <summary>
    /// Reads a PowerPoint file into a new deck. Its pictures go to the Live Output PC's library first, so every PC and
    /// screen has them. <paramref name="upload"/> stores one file and gives back its library name.
    /// </summary>
    public static async Task<(Deck Deck, IReadOnlyList<string> Notes)> ImportPptxAsync(string path, Func<string, Task<string>> upload, IProgress<string>? progress = null)
    {
        progress?.Report("Reading the slides…");
        var import = await Task.Run(() => PptxReader.Read(path));
        var notes = import.Notes.ToList();
        var names = new Dictionary<string, string>();
        var work = Path.Combine(Path.GetTempPath(), "nexora-pptx-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(work);
        try
        {
            var i = 0;
            foreach (var m in import.Media)
            {
                i++;
                var ext = Path.GetExtension(m.Name).ToLowerInvariant();
                if (ext is not (".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp" or ".mp4" or ".mov"))
                {
                    notes.Add($"A {ext.TrimStart('.')} file could not come across (NEXORA takes PNG, JPEG, GIF, BMP, WebP, MP4 and MOV).");
                    continue;
                }
                if (m.Bytes.Length > 200L * 1024 * 1024) { notes.Add("A video over 200 MB was left out: add it in Media & Playback."); continue; }
                progress?.Report($"Copying pictures and video to the Live Output PC ({i} of {import.Media.Count})…");
                var file = Path.Combine(work, m.Name);
                await File.WriteAllBytesAsync(file, m.Bytes);
                try
                {
                    var stored = await upload(file);
                    names[m.Name] = stored;
                    // Keep a copy here so this PC shows it straight away.
                    var local = Path.Combine(Nexora.Core.Config.AppPaths.MediaDir, stored);
                    if (!File.Exists(local)) { Directory.CreateDirectory(Nexora.Core.Config.AppPaths.MediaDir); File.Copy(file, local, overwrite: true); }
                }
                catch (Exception ex)
                {
                    notes.Add($"{m.Name} could not be copied: {ex.Message}");
                }
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        string? Map(string? f) => f is null ? null : names.TryGetValue(f, out var n) ? n : null;
        var deck = import.Deck with
        {
            Slides = import.Deck.Slides.Select(s => s with
            {
                BackgroundFile = Map(s.BackgroundFile),
                Objects = s.Objects.Where(o => o.Kind is not (SlideObjectKind.Picture or SlideObjectKind.Video) || Map(o.File) is not null)
                    .Select(o => o.File is null ? o : o with { File = Map(o.File) }).ToList(),
            }).ToList(),
        };
        return (deck, notes);
    }

    /// <summary>The "picture of each slide" way in: exactly as it looked, but not editable.</summary>
    public static async Task<(Deck Deck, IReadOnlyList<string> Notes)> ImportAsPicturesAsync(string path, Func<string, Task<string>> upload, IProgress<string>? progress = null)
    {
        var work = Path.Combine(Path.GetTempPath(), "nexora-pics-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(work);
        try
        {
            var pictures = await SlideImport.ToPicturesAsync(path, work, progress);
            if (pictures.Count == 0) throw new InvalidOperationException("No slides came out of that file.");
            double w = 1920, h = 1080;
            using (var first = new Bitmap(pictures[0])) (w, h) = Deck.Size(first.PixelSize.Width, first.PixelSize.Height);
            var slides = new List<DeckSlide>();
            var i = 0;
            foreach (var pic in pictures.Take(Deck.MaxSlides))
            {
                progress?.Report($"Copying slide {++i} of {pictures.Count}…");
                var stored = await upload(pic);
                var local = Path.Combine(Nexora.Core.Config.AppPaths.MediaDir, stored);
                if (!File.Exists(local)) File.Copy(pic, local, overwrite: true);
                slides.Add(new DeckSlide(DeckTemplates.NewSlideId(), [new SlideObject(DeckTemplates.NewObjectId(), SlideObjectKind.Picture, "slide picture", 0, 0, 1, 1, File: stored, Fit: PictureFit.Whole, Locked: true)]));
            }
            var deck = new Deck(Deck.NewId(), Path.GetFileNameWithoutExtension(path), slides, null, w, h);
            return (deck, ["Each slide came in as one picture: it looks exactly as it did, but the words cannot be changed here."]);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // ---------- Out ----------

    /// <summary>Writes the deck as an editable PowerPoint file. Call on the UI thread (QR codes are drawn here).</summary>
    public static IReadOnlyList<string> ExportPptx(Deck deck, string path)
    {
        var tmp = path + ".part";
        IReadOnlyList<string> notes;
        using (var fs = File.Create(tmp))
            notes = PptxWriter.Write(deck, fs, MediaFor, o => RenderObject(o, deck.Look, 600));
        File.Move(tmp, path, overwrite: true);
        return notes;
    }

    private static PptxPicture? MediaFor(string name)
    {
        if (MediaImages.PathOf(name) is not { } p || !File.Exists(p)) return null;
        var bytes = File.ReadAllBytes(p);
        var ext = Path.GetExtension(p).TrimStart('.').ToLowerInvariant();
        if (ext is "webp" or "bmp" or "gif")
        {
            // PowerPoint is happiest with PNG and JPEG.
            using var bmp = SKBitmap.Decode(bytes);
            if (bmp is null) return null;
            using var img = SKImage.FromBitmap(bmp);
            using var data = img.Encode(SKEncodedImageFormat.Png, 100);
            return new PptxPicture(data.ToArray(), "png", bmp.Width, bmp.Height);
        }
        using var codec = SKCodec.Create(new MemoryStream(bytes));
        return codec is null ? null : new PptxPicture(bytes, ext == "jpg" ? "jpeg" : ext, codec.Info.Width, codec.Info.Height);
    }

    /// <summary>One object drawn on its own, as a PNG (for QR codes in PowerPoint).</summary>
    private static PptxPicture? RenderObject(SlideObject o, DeckTheme theme, int size)
    {
        var square = o with { X = 0, Y = 0, W = 1, H = 1 };
        if (DeckRenderer.Object(square, theme, size, size, false) is not { } c) return null;
        var png = Render(c, size, size);
        return png is null ? null : new PptxPicture(png, "png", size, size);
    }

    /// <summary>Writes the deck as a PDF, a page a slide, as they look with every animation played. Hidden slides are left out.</summary>
    public static int ExportPdf(Deck deck, string path, bool includeHidden = false)
    {
        var d = deck.Clamped();
        var (w, h) = ((int)Math.Round(d.Width), (int)Math.Round(d.Height));
        // Pages at 72 points to the inch with the short side 7.5 inches, like PowerPoint's widescreen.
        var k = 540.0 / Math.Min(w, h);
        var tmp = path + ".part";
        var pages = 0;
        using (var fs = File.Create(tmp))
        using (var doc = SKDocument.CreatePdf(fs, new SKDocumentPdfMetadata { Title = d.Title, Creator = "NEXORA", Producer = "NEXORA", RasterDpi = 144 }))
        {
            foreach (var slide in d.Slides)
            {
                if (slide.Hidden && !includeHidden) continue;
                var control = DeckRenderer.AtStep(slide, d.Look, w, h, SlideMotion.Steps(slide));
                var png = Render(control, w, h);
                if (png is null) continue;
                using var bmp = SKBitmap.Decode(png);
                using var img = SKImage.FromBitmap(bmp);
                using var jpeg = img.Encode(SKEncodedImageFormat.Jpeg, 92);
                using var enc = SKImage.FromEncodedData(jpeg);
                var canvas = doc.BeginPage((float)(w * k), (float)(h * k));
                canvas.DrawImage(enc, SKRect.Create(0, 0, (float)(w * k), (float)(h * k)));
                doc.EndPage();
                pages++;
            }
            doc.Close();
        }
        File.Move(tmp, path, overwrite: true);
        return pages;
    }

    /// <summary>Draws a control off screen at a size and gives it back as PNG bytes.</summary>
    public static byte[]? Render(Control c, int w, int h)
    {
        try
        {
            var host = new Border { Width = w, Height = h, Child = c, Background = Brushes.Transparent };
            host.Measure(new Size(w, h));
            host.Arrange(new Rect(0, 0, w, h));
            host.UpdateLayout();
            using var rtb = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
            rtb.Render(host);
            using var ms = new MemoryStream();
            rtb.Save(ms);
            return ms.ToArray();
        }
        catch (Exception ex)
        {
            AppLog.Write("Could not draw a slide for export: " + ex.Message);
            return null;
        }
    }
}
