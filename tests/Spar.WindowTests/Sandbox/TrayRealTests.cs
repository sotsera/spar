using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;
using Spar.Hosting;
using Spar.Testing;
using Spar.TrayIcons;
using Spar.Windows;
using Spar.Windows.Testing;
using Microsoft.Win32;
using static Spar.WindowTests.FocusAndDialogTests;

namespace Spar.WindowTests;

/// <summary>
/// The Windows notification-area icon for real, in the guest's user session (<c>docs/app-model.md</c> 3.5; decision "The
/// menus and tray design, from the menus-tray spike"):
/// <list type="bullet">
/// <item>WindowHost's Production executable with <c>--tray</c>: its icon is there under its Production GUID, and so is
/// the entry Windows keeps for it; promoted to the taskbar, as the user does in Settings, it comes back after Explorer
/// restarts (<c>TaskbarCreated</c>); the close button hides the window, a real click on the icon shows it, and Quit from
/// the icon's menu, chosen with real keys, ends the app and takes the icon with it, the Production entry kept.</item>
/// <item>A Development build's icon, its GUID from the executable's path: its entry is gone once the icon is.</item>
/// </list>
/// Only in Windows Sandbox: an icon leaves an entry in the user's registry, and Explorer restarts.
/// </summary>
[Trait(SandboxLane.Trait, "UserSession")]
[Collection(nameof(UserSessionCollection))]
[SupportedOSPlatform("windows10.0.17763")]
public sealed partial class TrayRealTests
{
    private const string SettingsKey = @"Control Panel\NotifyIconSettings";
    private const uint WmClose = 0x0010;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task The_icon_hides_and_shows_the_window_and_Quit_takes_it_away()
    {
        SandboxLane.SkipUnlessUserSession();
        var guid = WindowsTray.IdentityOf("com.example.tests.WindowHost", null);
        await using var app = await SparBlackBox.LaunchAsync(Projects.WindowHost, options => options.Arguments.Add("--tray"), Token);
        await app.Window.GetByText("Ready", new() { Exact = true }).WaitForAsync();

        await StepAsync(() => IconRect(guid) is not null, "the icon is in the notification area");
        await StepAsync(() => Entry(guid) is not null, "Windows keeps an entry for the icon");

        // Promoted, as the user does in Settings, then Explorer restarts: the icon is added again on the new taskbar.
        using (var entry = Registry.CurrentUser.OpenSubKey($@"{SettingsKey}\{Entry(guid)}", writable: true))
        {
            entry!.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
        }

        var restarted = RestartExplorer();
        // Explorer reports the icon at once, with an empty rectangle until its taskbar is laid out.
        await StepAsync(() => IconRect(guid) is { } back && back.Right > back.Left && back.Bottom > back.Top, "the icon is back on the laid-out taskbar after Explorer restarted");
        SandboxLane.Note($"Tray: Explorer's taskbar back in {restarted} ms; the icon added again at {IconRect(guid)}");

        // The close button hides the window to the tray; a real click on the icon shows it again.
        var window = MainWindow(app.ProcessId);
        _ = PostMessageW(window, WmClose, 0, 0);
        await StepAsync(() => !IsWindowVisible(window), "the close button hid the window");
        Assert.False(app.HasExited);
        var icon = IconRect(guid)!.Value;
        RealInput.Click((icon.Left + icon.Right) / 2, (icon.Top + icon.Bottom) / 2);
        await StepAsync(() => IsWindowVisible(window), "a click on the icon showed the window");

        // The icon's menu, with real input: ArrowUp from nothing chosen takes the last item, Quit.
        RealInput.Click((icon.Left + icon.Right) / 2, (icon.Top + icon.Bottom) / 2, RealMouseButton.Right);
        await StepAsync(() => MenuWindow(app.ProcessId) != 0, "the icon's menu opened");
        await SandboxLane.EvidenceAsync(app, "tray-menu");
        RealInput.Press("ArrowUp");
        RealInput.Press("Enter");

        Assert.Equal(0, await app.WaitForExitAsync(Token));
        Assert.Null(IconRect(guid));
        Assert.NotNull(Entry(guid));
        SandboxLane.Note($"Tray: Quit ended the app with 0; the icon is gone and the Production entry {Entry(guid)} kept");
    }

    [Fact(Explicit = true)]
    [Trait("Surface", "Window")]
    public async Task A_development_icon_removes_its_own_entry()
    {
        SandboxLane.SkipUnlessUserSession();
        var executable = Path.Combine(AppContext.BaseDirectory, "TrayRealTests.dev.exe");
        var native = new WindowsTray("com.example.tests.TrayRealTests", executable, new HostLog(standardError: false));
        // A window first: the test process's one UI thread, which the icon's owner window then lives on.
        await using var host = await HostPage.OpenAsync();
        native.Attach(TestWindowProcess.Get("").Ui);
        var builder = new SparBuilder([]);
        builder.Tray(t => t.Icon("tray.png").Tooltip("Spar development tray").Menu(m => m.Item("Quit", TrayAction.Quit)));
        builder.TrayOptions!.IconPng = Convert.FromBase64String(TrayTests.Png);
        var tray = new SparTray(builder.TrayOptions, builder.Actions, builder.Services.BuildServiceProvider(), native);

        tray.Start();
        await StepAsync(() => IconRect(native.Guid) is not null && Entry(native.Guid) is not null, "the development icon and its entry are there");
        tray.Stop();

        await StepAsync(() => IconRect(native.Guid) is null, "the development icon is gone");
        Assert.Null(Entry(native.Guid));
        SandboxLane.Note($"Tray: a development icon ({native.Guid:B}) removed its own entry when it went");
    }

    /// <summary>The icon's rectangle on the screen, or null when the notification area has no icon of this GUID.</summary>
    private static unsafe Rect? IconRect(Guid guid)
    {
        var identifier = new Identifier { Size = (uint)sizeof(Identifier), Guid = guid };
        Rect rect;
        return Shell_NotifyIconGetRect(&identifier, &rect) >= 0 ? rect : null;
    }

    /// <summary>The name of the key Windows keeps under "Other system tray icons" for this GUID, or null.</summary>
    private static string? Entry(Guid guid)
    {
        var name = guid.ToString("B").ToUpperInvariant();
        using var settings = Registry.CurrentUser.OpenSubKey(SettingsKey);
        foreach (var key in settings?.GetSubKeyNames() ?? [])
        {
            using var entry = settings!.OpenSubKey(key);
            if (string.Equals(entry?.GetValue("IconGuid") as string, name, StringComparison.OrdinalIgnoreCase))
            {
                return key;
            }
        }

        return null;
    }

    /// <summary>
    /// Ends Explorer, as after a crash, and waits for its taskbar; the time until it is back, in milliseconds. Windows
    /// starts the shell again by itself: starting <c>explorer.exe</c> while it does opened a File Explorer window, which
    /// stayed on the desktop over the next tests' windows (the capture check's screenshot saw it), so the test starts one
    /// only when no taskbar came back, and closes any File Explorer window after.
    /// </summary>
    internal static long RestartExplorer()
    {
        var clock = Stopwatch.StartNew();
        foreach (var process in Process.GetProcessesByName("explorer"))
        {
            process.Kill();
            process.WaitForExit(5_000);
        }

        while (FindWindowW("Shell_TrayWnd", null) == 0 && clock.ElapsedMilliseconds < 10_000)
        {
            Thread.Sleep(100);
        }

        if (FindWindowW("Shell_TrayWnd", null) == 0)
        {
            Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
        }

        while (FindWindowW("Shell_TrayWnd", null) == 0 && clock.ElapsedMilliseconds < 30_000)
        {
            Thread.Sleep(100);
        }

        CloseFileExplorerWindows();

        return clock.ElapsedMilliseconds;
    }

    /// <summary>Closes File Explorer's windows (<c>CabinetWClass</c>), never the shell's own taskbar or desktop.</summary>
    private static void CloseFileExplorerWindows()
    {
        // The restarted shell may open its window a moment after the taskbar: look for a while.
        var until = Stopwatch.StartNew();
        while (until.ElapsedMilliseconds < 3_000)
        {
            nint window;
            while ((window = FindWindowExW(0, 0, "CabinetWClass", null)) != 0)
            {
                _ = PostMessageW(window, WmClose, 0, 0);
                Thread.Sleep(200);
                if (FindWindowExW(0, 0, "CabinetWClass", null) == window)
                {
                    break;
                }
            }

            Thread.Sleep(250);
        }
    }

    /// <summary>The app's visible top-level window of Spar's class: its main window (the tray's owner is never shown).</summary>
    private static nint MainWindow(int processId)
    {
        nint found = 0;
        nint window = 0;
        while ((window = FindWindowExW(0, window, "Spar.Window", null)) != 0)
        {
            _ = GetWindowThreadProcessId(window, out var owner);
            if (owner == processId && IsWindowVisible(window))
            {
                found = window;
                break;
            }
        }

        Assert.True(found != 0, "The app has a visible main window.");
        return found;
    }

    /// <summary>A visible popup menu window (<c>#32768</c>) of the app's process, or 0.</summary>
    private static nint MenuWindow(int processId)
    {
        nint window = 0;
        while ((window = FindWindowExW(0, window, "#32768", null)) != 0)
        {
            _ = GetWindowThreadProcessId(window, out var owner);
            if (owner == processId && IsWindowVisible(window))
            {
                return window;
            }
        }

        return 0;
    }

    private static async Task StepAsync(Func<bool> done, string what) =>
        await UntilAsync(() => Task.FromResult(done()), what, seconds: 20);

    [StructLayout(LayoutKind.Sequential)]
    private struct Identifier
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public Guid Guid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public override readonly string ToString() => $"({Left},{Top})–({Right},{Bottom})";
    }

    [LibraryImport("shell32.dll")]
    private static unsafe partial int Shell_NotifyIconGetRect(Identifier* identifier, Rect* rect);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowW(string className, string? title);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowExW(nint parent, nint after, string className, string? title);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out int processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(nint window, uint message, nint wParam, nint lParam);
}
