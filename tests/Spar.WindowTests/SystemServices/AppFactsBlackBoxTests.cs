using System.Diagnostics;
using System.Runtime.InteropServices;
using Spar.Testing;

namespace Spar.WindowTests;

/// <summary>
/// The package facts an executable carries (decision "M4a's decide-first questions", item 2), on WindowHost's
/// Production executable, which sets <c>SparAppName</c> and <c>SparAppIcon</c>: the name in the file's version
/// information, and the icon the build made from the PNG as the window's large and small icons, the small one the
/// smaller (what the taskbar and Alt+Tab show; the page draws the title bar).
/// </summary>
[Trait("Surface", "BlackBox")]
public sealed partial class AppFactsBlackBoxTests
{
    private const string AppName = "Spar Window Host";

    // GetClassLongPtr's indexes of the class's large and small icons.
    private const int ClassIcon = -14;
    private const int ClassSmallIcon = -34;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("OS", "Windows")]
    public void The_executables_version_information_names_the_app()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Version information is a Windows resource.");
        WindowSupport.SkipUnlessBlackBox();

        var version = FileVersionInfo.GetVersionInfo(Projects.WindowHost.ExecutablePath);

        Assert.Equal(AppName, version.ProductName);
        Assert.Equal(AppName, version.FileDescription);
    }

    [Fact]
    [Trait("OS", "Windows")]
    public async Task The_window_carries_the_apps_icon_at_both_sizes()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Window icons are Windows'; the Linux desktop takes the icon from the installed desktop file (M4b).");
        WindowSupport.SkipUnlessBlackBox();
        await using var app = await SparBlackBox.LaunchAsync(Projects.WindowHost, cancellationToken: Token);

        var window = Assert.Single(await app.Window.TopLevelWindowsAsync(), w => w.ClassName == "Spar.Window" && w.ProcessId == app.ProcessId);
        var large = GetClassLongPtrW(window.Handle, ClassIcon);
        var small = GetClassLongPtrW(window.Handle, ClassSmallIcon);

        Assert.NotEqual(0, large);
        Assert.NotEqual(0, small);

        // The app sizes them by its own system DPI; this test process is not DPI-aware, so it checks their order only.
        var largeSide = IconSide(large);
        var smallSide = IconSide(small);
        Assert.InRange(smallSide, 16, largeSide - 1);
        Assert.InRange(largeSide, 32, 256);
        Assert.Equal(0, await app.CloseAsync(Token));
    }

    /// <summary>The icon's width, from its colour bitmap.</summary>
    private static int IconSide(nint icon)
    {
        Assert.True(GetIconInfo(icon, out var info), $"GetIconInfo failed with {Marshal.GetLastPInvokeError()}.");
        try
        {
            Assert.Equal(Marshal.SizeOf<Bitmap>(), GetObjectW(info.Color, Marshal.SizeOf<Bitmap>(), out var bitmap));
            return bitmap.Width;
        }
        finally
        {
            DeleteObject(info.Color);
            DeleteObject(info.Mask);
        }
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetClassLongPtrW(nint window, int index);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetIconInfo(nint icon, out IconInfo info);

    [LibraryImport("gdi32.dll")]
    private static partial int GetObjectW(nint handle, int size, out Bitmap bitmap);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon;
        public int HotspotX;
        public int HotspotY;
        public nint Mask;
        public nint Color;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bitmap
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public nint Bits;
    }
}
