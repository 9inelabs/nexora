using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace Nexora.App.Services;

/// <summary>
/// Turns a PowerPoint, Keynote export or PDF into one picture per slide, for the media bin.
/// PDFs are drawn with PDFium (bundled). PowerPoint files are first saved as PDF by PowerPoint itself when it is
/// installed, or by LibreOffice; without either, the operator is asked to save the file as PDF.
/// </summary>
public static class SlideImport
{
    public static readonly string[] Extensions = [".pdf", ".pptx", ".ppt", ".pps", ".ppsx", ".odp", ".key"];

    public static bool Handles(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>The pictures, in slide order, in a fresh folder under <paramref name="workDir"/>.</summary>
    public static async Task<IReadOnlyList<string>> ToPicturesAsync(string path, string workDir, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".key")
            throw new SlideImportException("Keynote files open only on a Mac. In Keynote choose File › Export To › PDF, then import the PDF.");
        Directory.CreateDirectory(workDir);
        var pdf = path;
        if (ext != ".pdf")
        {
            progress?.Report("Saving the slides as PDF…");
            pdf = await ToPdfAsync(path, workDir, ct);
        }
        progress?.Report("Drawing the slides…");
        var name = SafeName(Path.GetFileNameWithoutExtension(path));
        return await Task.Run(() => RenderPdf(pdf, workDir, name, 1920, 1080, progress, ct), ct);
    }

    /// <summary>Letters, digits, spaces and dashes only, at most 40 characters.</summary>
    public static string SafeName(string s)
    {
        var clean = new string(s.Select(ch => char.IsLetterOrDigit(ch) || ch is ' ' or '-' or '_' ? ch : ' ').ToArray()).Trim();
        while (clean.Contains("  ")) clean = clean.Replace("  ", " ");
        if (clean.Length > 40) clean = clean[..40].Trim();
        return clean.Length == 0 ? "Slides" : clean;
    }

    /// <summary>The size a page is drawn at so it fits the box without stretching.</summary>
    public static (int W, int H) Fit(double pageW, double pageH, int boxW, int boxH)
    {
        if (pageW <= 0 || pageH <= 0) return (boxW, boxH);
        var scale = Math.Min(boxW / pageW, boxH / pageH);
        return (Math.Max(1, (int)Math.Round(pageW * scale)), Math.Max(1, (int)Math.Round(pageH * scale)));
    }

    // ---------------- PDF → pictures ----------------

    private static readonly object PdfGate = new();
    private static bool _pdfReady;

    public static IReadOnlyList<string> RenderPdf(string pdf, string outDir, string name, int boxW, int boxH, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var bytes = File.ReadAllBytes(pdf);
        var files = new List<string>();
        // PDFium is not thread-safe: one document at a time.
        lock (PdfGate)
        {
            if (!_pdfReady) { Pdfium.FPDF_InitLibrary(); _pdfReady = true; }
            var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            var doc = IntPtr.Zero;
            try
            {
                doc = Pdfium.FPDF_LoadMemDocument(pin.AddrOfPinnedObject(), bytes.Length, null);
                if (doc == IntPtr.Zero)
                    throw new SlideImportException(Pdfium.FPDF_GetLastError() == 4
                        ? "That PDF has a password. Save a copy without one, then import it."
                        : "That PDF could not be read. Try saving it again from the program that made it.");
                var count = Pdfium.FPDF_GetPageCount(doc);
                if (count <= 0) throw new SlideImportException("That file has no slides.");
                if (count > 300) throw new SlideImportException("That file has more than 300 slides. Split it, then import the parts.");
                for (var i = 0; i < count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    progress?.Report($"Drawing slide {i + 1} of {count}…");
                    var file = Path.Combine(outDir, $"{name} {i + 1:00}.png");
                    RenderPage(doc, i, file, boxW, boxH);
                    files.Add(file);
                }
            }
            finally
            {
                if (doc != IntPtr.Zero) Pdfium.FPDF_CloseDocument(doc);
                pin.Free();
            }
        }
        return files;
    }

    private static void RenderPage(IntPtr doc, int index, string file, int boxW, int boxH)
    {
        var page = Pdfium.FPDF_LoadPage(doc, index);
        if (page == IntPtr.Zero) throw new SlideImportException($"Slide {index + 1} could not be read.");
        var bmp = IntPtr.Zero;
        try
        {
            var (w, h) = Fit(Pdfium.FPDF_GetPageWidthF(page), Pdfium.FPDF_GetPageHeightF(page), boxW, boxH);
            bmp = Pdfium.FPDFBitmap_Create(w, h, 0);
            Pdfium.FPDFBitmap_FillRect(bmp, 0, 0, w, h, 0xFFFFFFFF);
            Pdfium.FPDF_RenderPageBitmap(bmp, page, 0, 0, w, h, 0, Pdfium.FPDF_ANNOT | Pdfium.FPDF_PRINTING);
            var stride = Pdfium.FPDFBitmap_GetStride(bmp);
            var buffer = Pdfium.FPDFBitmap_GetBuffer(bmp);
            // PDFium gives BGRx rows: exactly Skia's BGRA 8888, opaque.
            using var sk = new SKBitmap();
            sk.InstallPixels(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque), buffer, stride);
            using var data = sk.Encode(SKEncodedImageFormat.Png, 100);
            using var fs = File.Create(file);
            data.SaveTo(fs);
        }
        finally
        {
            if (bmp != IntPtr.Zero) Pdfium.FPDFBitmap_Destroy(bmp);
            Pdfium.FPDF_ClosePage(page);
        }
    }

    // ---------------- PowerPoint → PDF ----------------

    private static async Task<string> ToPdfAsync(string path, string workDir, CancellationToken ct)
    {
        var pdf = Path.Combine(workDir, Path.GetFileNameWithoutExtension(path) + ".pdf");
        if (OperatingSystem.IsWindows() && await ViaPowerPointAsync(path, pdf, ct) && File.Exists(pdf)) return pdf;
        if (FindLibreOffice() is { } soffice && await ViaLibreOfficeAsync(soffice, path, workDir, ct) && File.Exists(pdf)) return pdf;
        throw new SlideImportException("PowerPoint (or LibreOffice) is not installed on this PC, so NEXORA cannot open the slides. " +
            "In PowerPoint choose File › Save As › PDF, then import the PDF here.");
    }

    /// <summary>Asks PowerPoint to save the file as PDF (its own drawing, so fonts and layouts match exactly).</summary>
    private static async Task<bool> ViaPowerPointAsync(string path, string pdf, CancellationToken ct)
    {
        static string Q(string s) => "'" + s.Replace("'", "''") + "'";
        var script = "$ErrorActionPreference='Stop';" +
                     "$app=New-Object -ComObject PowerPoint.Application;" +
                     $"$p=$app.Presentations.Open({Q(path)},$true,$false,$false);" +
                     $"$p.SaveAs({Q(pdf)},32);$p.Close();" +
                     "if($app.Presentations.Count -eq 0){$app.Quit()}";
        return await RunAsync("powershell.exe", ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script], TimeSpan.FromMinutes(3), ct);
    }

    private static Task<bool> ViaLibreOfficeAsync(string soffice, string path, string outDir, CancellationToken ct) =>
        RunAsync(soffice, ["--headless", "--norestore", "--convert-to", "pdf", "--outdir", outDir, path], TimeSpan.FromMinutes(3), ct);

    private static string? FindLibreOffice()
    {
        string[] candidates = OperatingSystem.IsWindows()
            ? [@"C:\Program Files\LibreOffice\program\soffice.exe", @"C:\Program Files (x86)\LibreOffice\program\soffice.exe"]
            : ["/usr/bin/soffice", "/usr/bin/libreoffice", "/usr/local/bin/soffice"];
        return candidates.FirstOrDefault(File.Exists);
    }

    private static async Task<bool> RunAsync(string exe, IReadOnlyList<string> args, TimeSpan timeout, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return false;
            _ = p.StandardOutput.ReadToEndAsync(ct);
            var err = p.StandardError.ReadToEndAsync(ct);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            try { await p.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException)
            {
                try { p.Kill(true); } catch (Exception) { }
                throw;
            }
            if (p.ExitCode != 0) AppLog.Write($"Slide import ({Path.GetFileName(exe)}): exit {p.ExitCode} {await err}");
            return p.ExitCode == 0;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return false; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Write($"Slide import ({Path.GetFileName(exe)}): {ex.Message}");
            return false;
        }
    }

    private static class Pdfium
    {
        private const string Lib = "pdfium";
        public const int FPDF_ANNOT = 0x01;
        public const int FPDF_PRINTING = 0x800;

        [DllImport(Lib)] public static extern void FPDF_InitLibrary();
        [DllImport(Lib)] public static extern IntPtr FPDF_LoadMemDocument(IntPtr data, int size, [MarshalAs(UnmanagedType.LPStr)] string? password);
        [DllImport(Lib)] public static extern void FPDF_CloseDocument(IntPtr doc);
        [DllImport(Lib)] public static extern uint FPDF_GetLastError();
        [DllImport(Lib)] public static extern int FPDF_GetPageCount(IntPtr doc);
        [DllImport(Lib)] public static extern IntPtr FPDF_LoadPage(IntPtr doc, int index);
        [DllImport(Lib)] public static extern void FPDF_ClosePage(IntPtr page);
        [DllImport(Lib)] public static extern float FPDF_GetPageWidthF(IntPtr page);
        [DllImport(Lib)] public static extern float FPDF_GetPageHeightF(IntPtr page);
        [DllImport(Lib)] public static extern IntPtr FPDFBitmap_Create(int width, int height, int alpha);
        [DllImport(Lib)] public static extern void FPDFBitmap_FillRect(IntPtr bitmap, int left, int top, int width, int height, uint color);
        [DllImport(Lib)] public static extern IntPtr FPDFBitmap_GetBuffer(IntPtr bitmap);
        [DllImport(Lib)] public static extern int FPDFBitmap_GetStride(IntPtr bitmap);
        [DllImport(Lib)] public static extern void FPDFBitmap_Destroy(IntPtr bitmap);
        [DllImport(Lib)] public static extern void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);
    }
}

public sealed class SlideImportException(string message) : Exception(message);
