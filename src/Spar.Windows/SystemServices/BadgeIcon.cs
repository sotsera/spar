using System.Globalization;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Spar.Windows.SystemServices;

/// <summary>
/// The taskbar overlay's badge (decision "M3f: the system-services spike's proposals", item 6): a disc in the theme's
/// accent colour with the count in white or black, whichever reads better on it, at the overlay's size
/// (<c>SM_CXSMICON</c> at the window's DPI). The count is "9+" above 9 at 16 px, where "99+" could not be read, and
/// "99+" above 99 at larger sizes. The disc's edge is smoothed by sampling each pixel 4 × 4 times; the text is GDI's,
/// drawn in greyscale and read back as coverage. Or the app's own PNG at that size. UI thread.
/// </summary>
internal static unsafe class BadgeIcon
{
    /// <summary>The sub-pixel samples per side of the disc's edge.</summary>
    private const int Samples = 4;

    /// <summary>The text shown for <paramref name="count"/> at <paramref name="size"/> pixels.</summary>
    public static string Text(int count, int size) => size <= 16
        ? count > 9 ? "9+" : count.ToString(CultureInfo.InvariantCulture)
        : count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture);

    /// <summary>The badge as an icon the caller destroys; 0 when GDI could not make it.</summary>
    public static HICON Count(int count, int size, uint accent)
    {
        var pixels = Render(Text(count, size), size, accent);
        return pixels is null ? HICON.Null : IconOf(pixels, size);
    }

    /// <summary>The app's PNG as an icon of <paramref name="size"/> pixels the caller destroys; 0 when it is not one.</summary>
    public static HICON Png(ReadOnlySpan<byte> png, int size)
    {
        fixed (byte* bits = png)
        {
            return PInvoke.CreateIconFromResourceEx(bits, (uint)png.Length, true, 0x00030000, size, size, IMAGE_FLAGS.LR_DEFAULTCOLOR);
        }
    }

    /// <summary>
    /// The theme's accent colour as <c>0x00RRGGBB</c>: the one Windows' personalisation stores for the taskbar and
    /// title bars, else the system's highlight colour.
    /// </summary>
    public static uint Accent()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (key?.GetValue("AccentColor") is int stored)
            {
                // Stored as 0xAABBGGRR.
                var abgr = unchecked((uint)stored);
                return ((abgr & 0xFF) << 16) | (abgr & 0xFF00) | ((abgr >> 16) & 0xFF);
            }
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // The highlight colour below.
        }

        var highlight = PInvoke.GetSysColor(SYS_COLOR_INDEX.COLOR_HIGHLIGHT);
        return ((highlight & 0xFF) << 16) | (highlight & 0xFF00) | ((highlight >> 16) & 0xFF);
    }

    /// <summary>
    /// The badge's pixels, top-down <c>0xAARRGGBB</c> with straight alpha, as an icon's colour bitmap holds them; null
    /// when GDI could not draw the text.
    /// </summary>
    internal static uint[]? Render(string text, int size, uint accent)
    {
        var coverage = TextCoverage(text, size);
        if (coverage is null)
        {
            return null;
        }

        var ink = Luminance(accent) > 0.6 ? 0x000000u : 0xFFFFFFu;
        var pixels = new uint[size * size];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var disc = DiscCoverage(x, y, size);
                if (disc == 0)
                {
                    continue;
                }

                var textShare = coverage[(y * size) + x] / 255.0;
                var colour = Mix(accent, ink, textShare);
                var alpha = (uint)Math.Round(disc * 255);
                pixels[(y * size) + x] = (alpha << 24) | colour;
            }
        }

        return pixels;
    }

    /// <summary>The share of pixel (<paramref name="x"/>, <paramref name="y"/>) inside the disc that fills the square.</summary>
    private static double DiscCoverage(int x, int y, int size)
    {
        var radius = size / 2.0;
        var inside = 0;
        for (var sy = 0; sy < Samples; sy++)
        {
            for (var sx = 0; sx < Samples; sx++)
            {
                var dx = x + ((sx + 0.5) / Samples) - radius;
                var dy = y + ((sy + 0.5) / Samples) - radius;
                if ((dx * dx) + (dy * dy) <= radius * radius)
                {
                    inside++;
                }
            }
        }

        return inside / (double)(Samples * Samples);
    }

    /// <summary>
    /// The text drawn white on black in a bitmap of the badge's size, bold, as large as fits in about 86 % of the width
    /// and 80 % of the height, centred: each pixel's green channel is its coverage. Greyscale smoothing, not ClearType,
    /// whose colour fringes would show on the disc.
    /// </summary>
    private static byte[]? TextCoverage(string text, int size)
    {
        var info = new BITMAPINFO();
        info.bmiHeader.biSize = (uint)sizeof(BITMAPINFOHEADER);
        info.bmiHeader.biWidth = size;
        info.bmiHeader.biHeight = -size;
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = 32;
        info.bmiHeader.biCompression = 0;

        var dc = PInvoke.CreateCompatibleDC(HDC.Null);
        if (dc.IsNull)
        {
            return null;
        }

        void* bits;
        var bitmap = PInvoke.CreateDIBSection(dc, &info, DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0);
        if (bitmap.IsNull)
        {
            PInvoke.DeleteDC(dc);
            return null;
        }

        var font = HFONT.Null;
        var previousBitmap = PInvoke.SelectObject(dc, bitmap);
        try
        {
            new Span<byte>(bits, size * size * 4).Clear();
            font = FittingFont(dc, text, size);
            var previousFont = PInvoke.SelectObject(dc, font);
            PInvoke.SetTextColor(dc, new COLORREF(0x00FFFFFF));
            PInvoke.SetBkMode(dc, BACKGROUND_MODE.TRANSPARENT);
            var bounds = new RECT { left = 0, top = 0, right = size, bottom = size };
            fixed (char* characters = text)
            {
                PInvoke.DrawText(dc, characters, text.Length, &bounds, DRAW_TEXT_FORMAT.DT_CENTER | DRAW_TEXT_FORMAT.DT_VCENTER | DRAW_TEXT_FORMAT.DT_SINGLELINE | DRAW_TEXT_FORMAT.DT_NOPREFIX);
            }

            PInvoke.GdiFlush();
            PInvoke.SelectObject(dc, previousFont);
            var coverage = new byte[size * size];
            var source = new ReadOnlySpan<byte>(bits, size * size * 4);
            for (var index = 0; index < coverage.Length; index++)
            {
                coverage[index] = source[(index * 4) + 1];
            }

            return coverage;
        }
        finally
        {
            PInvoke.SelectObject(dc, previousBitmap);
            if (!font.IsNull)
            {
                PInvoke.DeleteObject(font);
            }

            PInvoke.DeleteObject(bitmap);
            PInvoke.DeleteDC(dc);
        }
    }

    /// <summary>A bold Segoe UI as large as fits the text in the badge; the caller deletes it.</summary>
    private static HFONT FittingFont(HDC dc, string text, int size)
    {
        var height = (int)Math.Round(size * 0.8);
        while (true)
        {
            HFONT font;
            fixed (char* face = "Segoe UI")
            {
                font = PInvoke.CreateFont(
                    -height, 0, 0, 0, 700, 0, 0, 0, FONT_CHARSET.DEFAULT_CHARSET, FONT_OUTPUT_PRECISION.OUT_TT_PRECIS,
                    FONT_CLIP_PRECISION.CLIP_DEFAULT_PRECIS, FONT_QUALITY.ANTIALIASED_QUALITY, 0, face);
            }

            var previous = PInvoke.SelectObject(dc, font);
            SIZE extent;
            fixed (char* characters = text)
            {
                PInvoke.GetTextExtentPoint32W(dc, characters, text.Length, &extent);
            }

            PInvoke.SelectObject(dc, previous);
            if (extent.cx <= size * 0.86 || height <= 6)
            {
                return font;
            }

            PInvoke.DeleteObject(font);
            height--;
        }
    }

    /// <summary>The pixels as an icon: a 32-bit colour bitmap with its alpha, and an empty mask, which alpha overrides.</summary>
    private static HICON IconOf(uint[] pixels, int size)
    {
        var info = new BITMAPINFO();
        info.bmiHeader.biSize = (uint)sizeof(BITMAPINFOHEADER);
        info.bmiHeader.biWidth = size;
        info.bmiHeader.biHeight = -size;
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = 32;
        info.bmiHeader.biCompression = 0;

        void* bits;
        var colour = PInvoke.CreateDIBSection(HDC.Null, &info, DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0);
        if (colour.IsNull)
        {
            return HICON.Null;
        }

        var mask = PInvoke.CreateBitmap(size, size, 1, 1, null);
        try
        {
            pixels.AsSpan().CopyTo(new Span<uint>(bits, pixels.Length));
            var icon = new ICONINFO { fIcon = true, hbmColor = colour, hbmMask = mask };
            return PInvoke.CreateIconIndirect(&icon);
        }
        finally
        {
            PInvoke.DeleteObject(colour);
            PInvoke.DeleteObject(mask);
        }
    }

    private static double Luminance(uint rgb) =>
        ((0.2126 * ((rgb >> 16) & 0xFF)) + (0.7152 * ((rgb >> 8) & 0xFF)) + (0.0722 * (rgb & 0xFF))) / 255;

    /// <summary><paramref name="from"/> towards <paramref name="to"/> by <paramref name="share"/>, both <c>0x00RRGGBB</c>.</summary>
    private static uint Mix(uint from, uint to, double share)
    {
        uint Channel(int shift)
        {
            var a = (from >> shift) & 0xFF;
            var b = (to >> shift) & 0xFF;
            return (uint)Math.Round(a + ((b - (double)a) * share)) << shift;
        }

        return Channel(16) | Channel(8) | Channel(0);
    }
}
