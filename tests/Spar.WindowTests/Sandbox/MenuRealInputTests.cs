using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Spar.Testing;
using static Spar.WindowTests.FocusAndDialogTests;

namespace Spar.WindowTests;

/// <summary>
/// The native context menu with real input, on WindowHost's Production executable in the guest's user session
/// (decision "The menus and tray design, from the menus-tray spike", item 4): a real right click on the page's menu
/// area opens a Win32 popup menu at the pointer, UI Automation reads its items, real keys choose an action and an item
/// of the submenu, Escape dismisses it, and a click outside closes it and reaches the page, as Windows' menus do. The
/// time from the right click to the menu's window shown is the context-menu budget (plan, "Provisional budgets": 50 ms,
/// median), recorded in the evidence.
/// </summary>
[Trait(SandboxLane.Trait, "UserSession")]
[Collection(nameof(UserSessionCollection))]
[SupportedOSPlatform("windows10.0.17763")]
public sealed partial class MenuRealInputTests
{
    private const int Runs = 10;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task A_right_click_opens_the_native_menu_and_real_keys_choose_its_items()
    {
        SandboxLane.SkipUnlessUserSession();
        await using var app = await SparBlackBox.LaunchAsync(Projects.WindowHost, cancellationToken: Token);
        await app.Window.GetByText("Ready", new() { Exact = true }).WaitForAsync();

        // The menus section is the page's last: End scrolls it into view, where it has a rectangle to click.
        await app.Window.ActivateAsync();
        await app.Window.PressAsync("End");
        var area = await app.Window.GetByText("Right-click for the menu", new() { Exact = true }).BoundsAsync();
        // The action line is in an earlier section, scrolled out of view: the text is read from the tree, not on screen.
        var menuStatus = (string text) => app.Window.GetByText(text, new() { Exact = true })
            .WaitForAsync(new() { Timeout = 5_000, State = SparWaitForState.Attached });

        // The budget: a real right click to the menu's window shown, then Escape.
        var times = new List<double>();
        for (var run = 0; run < Runs; run++)
        {
            times.Add(await OpenAsync(app, area.Center.X, area.Center.Y));
            await app.Window.PressAsync("Escape");
            await menuStatus("Menu: dismissed");
            await UntilAsync(() => Task.FromResult(MenuWindow(app.ProcessId) == 0), "the menu closes");
        }

        times.Sort();
        var median = (times[(Runs / 2) - 1] + times[Runs / 2]) / 2;
        SandboxLane.Note(string.Create(
            CultureInfo.InvariantCulture,
            $"Context menu, a real right click to the native menu shown: median {median:0.0} ms, min {times[0]:0.0}, max {times[^1]:0.0} ({Runs} runs: {string.Join(", ", times.Select(time => time.ToString("0.0", CultureInfo.InvariantCulture)))})"));

        // The items, as UI Automation reads them, at the pointer.
        await OpenAsync(app, area.Center.X, area.Center.Y);
        var menu = await MenuAsync(app);
        await SandboxLane.EvidenceAsync(app, "menu-open");
        Assert.Equal(["Search", "Rename", "Wrap lines", "Disabled item", "More"], menu.MenuItems.Select(Label).Where(label => label.Length > 0));

        // Real keys: Down to the first item, Enter chooses it, and the page runs its action.
        await app.Window.PressAsync("ArrowDown");
        await app.Window.PressAsync("Enter");
        await menuStatus("Action: search");
        await menuStatus("Menu: chosen search");

        // Up goes to the last item, the submenu; Right opens it, Enter chooses its item.
        await OpenAsync(app, area.Center.X, area.Center.Y);
        await app.Window.PressAsync("ArrowUp");
        await app.Window.PressAsync("ArrowRight");
        await UntilAsync(async () => (await app.Window.TopLevelWindowsAsync()).Any(window => window.MenuItems.Select(Label).Contains("Inside")), "the submenu opens");
        await SandboxLane.EvidenceAsync(app, "menu-submenu");
        await app.Window.PressAsync("Enter");
        await menuStatus("Menu: inside");

        // A click outside closes the menu with nothing chosen, and reaches the page: Windows passes it on.
        await OpenAsync(app, area.Center.X, area.Center.Y);
        var scope = await app.Window.GetByRole(SparRole.Button, new() { Name = "Scope the search", Exact = true }).BoundsAsync();
        RealInput.Click(scope.Center.X, scope.Center.Y);
        await menuStatus("Menu: dismissed");
        await menuStatus("Action: scope on (Ctrl+K)");
        await SandboxLane.EvidenceAsync(app, "menu-closed");
    }

    /// <summary>A real right click at the point, and the milliseconds until the app's menu window is shown.</summary>
    private static async Task<double> OpenAsync(SparBlackBoxApp app, int x, int y)
    {
        var started = Stopwatch.GetTimestamp();
        var shown = Task.Factory.StartNew(
            () =>
            {
                // Polled off the test's own thread, 1 ms apart, as the spike measured it.
                var limit = started + (Stopwatch.Frequency * 5);
                while (Stopwatch.GetTimestamp() < limit)
                {
                    if (MenuWindow(app.ProcessId) != 0)
                    {
                        return Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    }

                    Thread.Sleep(1);
                }

                return double.NaN;
            },
            Token,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
        RealInput.Click(x, y, RealMouseButton.Right);
        var time = await shown;
        if (double.IsNaN(time))
        {
            await SandboxLane.EvidenceAsync(app, "menu-not-shown");
            Assert.Fail("The right click showed no menu within 5 s.");
        }

        return time;
    }

    private static async Task<TopLevelWindow> MenuAsync(SparBlackBoxApp app)
    {
        TopLevelWindow? menu = null;
        await UntilAsync(
            async () => (menu = (await app.Window.TopLevelWindowsAsync()).FirstOrDefault(window => window.MenuItems.Select(Label).Contains("Search"))) is not null,
            "UI Automation sees the menu");
        return menu!;
    }

    /// <summary>A menu item's name without the shortcut Windows may append after a tab.</summary>
    private static string Label(string name) => name.Split('\t')[0].Trim();

    /// <summary>A visible popup menu window (<c>#32768</c>) of the app's process, or 0.</summary>
    private static nint MenuWindow(int processId)
    {
        var window = (nint)0;
        while ((window = FindWindowExW(0, window, "#32768", null)) != 0)
        {
            if (IsWindowVisible(window) && GetWindowThreadProcessId(window, out var owner) != 0 && owner == processId)
            {
                return window;
            }
        }

        return 0;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowExW(nint parent, nint after, string className, string? title);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint processId);
}
