using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Nexora.App.Services;

namespace Nexora.App.Controls;

/// <summary>
/// The eyedropper: lays an invisible sheet over every screen, shows a magnifier beside the pointer, and
/// takes the colour under the pointer on click. Esc or a right click stops without picking. Works on
/// anything shown on any screen: a picture, the logo, a camera, another program.
/// </summary>
public static class ScreenColourPicker
{
    private const int Grab = 11;      // pixels across in the magnifier
    private const int Zoom = 10;      // each pixel drawn this big
    private static bool _busy;

    /// <summary>Windows only: it reads the screen through Windows itself.</summary>
    public static bool IsAvailable { get; set; } = OperatingSystem.IsWindows();

    public static Task<Color?> PickAsync(TopLevel? owner)
    {
        if (!IsAvailable || _busy) return Task.FromResult<Color?>(null);
        _busy = true;
        var done = new TaskCompletionSource<Color?>();
        var sheets = new List<Window>();

        void Finish(Color? c)
        {
            if (done.Task.IsCompleted) return;
            foreach (var w in sheets) { try { w.Close(); } catch { } }
            _busy = false;
            done.TrySetResult(c);
            if (owner is Window ow) { try { ow.Activate(); } catch { } }
        }

        try
        {
            var screens = owner?.Screens?.All ?? (IReadOnlyList<Screen>)Array.Empty<Screen>();
            if (screens.Count == 0) { _busy = false; return Task.FromResult<Color?>(null); }
            foreach (var s in screens) sheets.Add(Sheet(s, Finish));
            foreach (var w in sheets) w.Show();
            // Keyboard focus goes to the sheet under the pointer so Esc works straight away.
            var under = Win.Cursor() is { } p ? sheets.FirstOrDefault(w => w.Tag is Screen sc && sc.Bounds.Contains(p)) : null;
            (under ?? sheets[0]).Activate();
        }
        catch (Exception ex)
        {
            AppLog.Write("Eyedropper: " + ex.Message);
            Finish(null);
        }
        return done.Task;
    }

    private static Window Sheet(Screen screen, Action<Color?> finish)
    {
        var scale = screen.Scaling <= 0 ? 1 : screen.Scaling;
        var loupe = new Loupe { IsVisible = false };
        var canvas = new Canvas { Background = Brushes.Transparent, Children = { loupe } };
        var w = new Window
        {
            Tag = screen,
            SystemDecorations = SystemDecorations.None,
            ShowInTaskbar = false,
            Topmost = true,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Position = screen.Bounds.Position,
            Width = screen.Bounds.Width / scale,
            Height = screen.Bounds.Height / scale,
            // Nearly clear, so the screen shows through but every click lands here and not on what is underneath.
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
            TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
            Cursor = new Cursor(StandardCursorType.Cross),
            Content = canvas,
            Title = "Pick a colour",
        };
        w.Opened += (_, _) =>
        {
            // Keep the sheet and its magnifier out of the pixels we read (Windows 10 2004 and later).
            if (w.TryGetPlatformHandle()?.Handle is { } h) Win.HideFromCapture(h);
        };

        void Update(Point dip)
        {
            if (Win.Cursor() is not { } at) return;
            var pixels = Win.Read(at.X - Grab / 2, at.Y - Grab / 2, Grab, Grab);
            if (pixels is null) return;
            loupe.Show(pixels);
            // Beside the pointer, flipped near the edges so it stays on the screen.
            var x = dip.X + 24;
            var y = dip.Y + 24;
            if (x + Loupe.Size > w.Width) x = dip.X - 24 - Loupe.Size;
            if (y + Loupe.Size + 30 > w.Height) y = dip.Y - 24 - Loupe.Size - 30;
            Canvas.SetLeft(loupe, x);
            Canvas.SetTop(loupe, y);
            loupe.IsVisible = true;
        }

        w.PointerMoved += (_, e) => Update(e.GetPosition(canvas));
        w.PointerExited += (_, _) => loupe.IsVisible = false;
        w.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            if (e.GetCurrentPoint(w).Properties.IsLeftButtonPressed)
            {
                Color? c = Win.Cursor() is { } at && Win.Read(at.X, at.Y, 1, 1) is { } px ? px.Centre : null;
                finish(c);
            }
            else finish(null);
        };
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; finish(null); } };
        return w;
    }

    /// <summary>A square of pixels read off the screen, top row first.</summary>
    public sealed class Pixels
    {
        public required int Width { get; init; }
        public required int Height { get; init; }
        public required byte[] Bgra { get; init; }

        public Color At(int x, int y)
        {
            var i = (y * Width + x) * 4;
            return Color.FromRgb(Bgra[i + 2], Bgra[i + 1], Bgra[i]);
        }

        public Color Centre => At(Width / 2, Height / 2);
    }

    /// <summary>The magnifier: the pixels round the pointer, the one picked outlined, and its code.</summary>
    public sealed class Loupe : Border
    {
        public const double Size = Grab * Zoom;
        private readonly Image _image = new() { Width = Size, Height = Size, Stretch = Stretch.Fill };
        private readonly Border _chip = new() { Width = 14, Height = 14, CornerRadius = new CornerRadius(4), BorderBrush = Brushes.White, BorderThickness = new Thickness(1) };
        private readonly TextBlock _code = new() { FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };

        public Loupe()
        {
            RenderOptions.SetBitmapInterpolationMode(_image, BitmapInterpolationMode.None);
            Background = new SolidColorBrush(Color.FromRgb(0x19, 0x1A, 0x1E));
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255));
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(10);
            Padding = new Thickness(6);
            IsHitTestVisible = false;
            var mark = new Border
            {
                Width = Zoom + 2, Height = Zoom + 2, BorderBrush = Brushes.White, BorderThickness = new Thickness(1.5),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                BoxShadow = new BoxShadows(new BoxShadow { Blur = 2, Color = Colors.Black }),
            };
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = new Panel { Children = { _image, mark } } },
                    new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 7, Margin = new Thickness(2, 0, 0, 2), Children = { _chip, _code } },
                },
            };
        }

        public void Show(Pixels px)
        {
            var bmp = new WriteableBitmap(new PixelSize(px.Width, px.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            using (var fb = bmp.Lock())
            {
                for (var row = 0; row < px.Height; row++)
                    Marshal.Copy(px.Bgra, row * px.Width * 4, fb.Address + row * fb.RowBytes, px.Width * 4);
            }
            _image.Source = bmp;
            // After the source: the app smooths every picture when its source changes, and these pixels must stay sharp.
            RenderOptions.SetBitmapInterpolationMode(_image, BitmapInterpolationMode.None);
            var c = px.Centre;
            _chip.Background = new SolidColorBrush(c);
            _code.Text = ColourMath.Hex(c);
        }
    }

    /// <summary>The few Windows calls the eyedropper needs.</summary>
    private static class Win
    {
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount;
            public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant;
        }

        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
        [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER info, uint usage);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);

        private const uint SrcCopy = 0x00CC0020, WdaExcludeFromCapture = 0x11;

        public static PixelPoint? Cursor()
        {
            try { return GetCursorPos(out var p) ? new PixelPoint(p.X, p.Y) : null; }
            catch { return null; }
        }

        public static void HideFromCapture(IntPtr hwnd)
        {
            try { SetWindowDisplayAffinity(hwnd, WdaExcludeFromCapture); } catch { }
        }

        /// <summary>Reads a block of screen pixels, in screen pixels (not scaled).</summary>
        public static Pixels? Read(int x, int y, int w, int h)
        {
            IntPtr screen = IntPtr.Zero, mem = IntPtr.Zero, bmp = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                screen = GetDC(IntPtr.Zero);
                mem = CreateCompatibleDC(screen);
                bmp = CreateCompatibleBitmap(screen, w, h);
                old = SelectObject(mem, bmp);
                if (!BitBlt(mem, 0, 0, w, h, screen, x, y, SrcCopy)) return null;
                SelectObject(mem, old);
                old = IntPtr.Zero;
                var info = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, // top row first
                    biPlanes = 1, biBitCount = 32, biCompression = 0,
                };
                var bits = new byte[w * h * 4];
                if (GetDIBits(mem, bmp, 0, (uint)h, bits, ref info, 0) == 0) return null;
                return new Pixels { Width = w, Height = h, Bgra = bits };
            }
            catch (Exception ex)
            {
                AppLog.Write("Eyedropper read: " + ex.Message);
                return null;
            }
            finally
            {
                if (old != IntPtr.Zero) SelectObject(mem, old);
                if (bmp != IntPtr.Zero) DeleteObject(bmp);
                if (mem != IntPtr.Zero) DeleteDC(mem);
                if (screen != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screen);
            }
        }
    }
}
