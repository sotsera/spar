using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using WireShapes.Tests;

namespace Spar.WindowTests;

/// <summary>
/// The native context menu and dialogs on Linux with real input, on the bridge probe's Production executable on the tests'
/// private Xvfb (decision "The menus and tray design, from the menus-tray spike", item 5): a real right click on the page shows
/// a <c>GtkPopoverMenu</c> as a window of its own; the first item starts selected, so Return runs the action; keys skip
/// the disabled item to reach the submenu, whose item runs; Escape dismisses it; a click outside closes it without
/// reaching the page, as GTK's menus do. The time from the right click to the menu's window shown is the context-menu
/// budget (plan, "Provisional budgets": 50 ms, median), recorded in the run's budgets.txt.
/// </summary>
[SupportedOSPlatform("linux")]
[Collection(nameof(ProbeCollection))]
[Trait("Surface", "BlackBox")]
[Trait("App", "BridgeProbe")]
public sealed class LinuxMenuTests
{
    private const int Runs = 10;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task A_right_click_shows_the_popover_menu_and_real_keys_choose_its_items()
    {
        var display = ProbeApp.Display();
        await using var app = await ProbeApp.StartAsync("native-menu");
        await app.WaitForAsync("probe note: native menu ready");
        var window = X11Frames.MainWindow(display, app.Id);
        var windows = app.WindowCount();

        // The budget: a real right click to the menu's window shown, then Escape.
        var times = new List<double>();
        for (var run = 1; run <= Runs; run++)
        {
            times.Add(await OpenAsync(app, display, window, windows));
            XTest.Press(display, "Escape");
            await NoteCountAsync(app, "menu: dismissed", run);
            await Waits.UntilAsync(() => app.WindowCount() == windows, Patience, "the menu closes");
        }

        Budgets.Record(
            "Context menu: a real right click to the popover's window shown (Linux, XTEST, the probe's Production build)",
            Budgets.Summary(times) + " [" + string.Join(", ", times.Select(time => time.ToString("0.0", CultureInfo.InvariantCulture))) + "]");

        // The first item starts selected: Return runs the action.
        await OpenAsync(app, display, window, windows);
        XTest.Press(display, "Return");
        await NoteCountAsync(app, "menu: chose search", 1);

        // Down to Wrap lines, Down past the disabled item to the submenu, which Return opens with its back button
        // first; Down to its item, which Return runs.
        await OpenAsync(app, display, window, windows);
        XTest.Press(display, "Down");
        XTest.Press(display, "Down");
        XTest.Press(display, "Return");
        await Task.Delay(300, TestContext.Current.CancellationToken);
        XTest.Press(display, "Down");
        XTest.Press(display, "Return");
        await NoteCountAsync(app, "menu: chose inside", 1);

        // A click outside closes the menu with nothing chosen, and GTK keeps the click from the page.
        await OpenAsync(app, display, window, windows);
        XTest.ClickMiddle(display, window, dx: -200, dy: -150);
        await NoteCountAsync(app, "menu: dismissed", Runs + 1);
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Assert.DoesNotContain("probe note: page click", app.Log(), StringComparison.Ordinal);

        app.RequestClose();
        Assert.Equal(0, await app.WaitForExitAsync());
    }

    /// <summary>
    /// The native dialogs on Linux (decision "The menus and tray design, from the menus-tray spike", item 7): the page's
    /// <c>dialogs.message</c> and the browser's <c>alert</c> and <c>confirm</c> as <c>GtkAlertDialog</c>s that AT-SPI reads
    /// and presses, with the page's script waiting until each is answered; <c>prompt</c> as a modal window whose entry
    /// holds the default text, Return accepting it and Escape cancelling.
    /// </summary>
    [Fact]
    public async Task Messages_and_the_browsers_dialogs_are_native_GTK_dialogs()
    {
        var display = ProbeApp.Display();
        await using var app = await ProbeApp.StartAsync("native-dialogs");
        await app.WaitForAsync("probe note: dialogs ready");

        var message = await app.App.WaitForDialogAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Contains("Delete the order?", message.Text, StringComparison.Ordinal);
        Assert.Equal(["Delete", "Keep"], message.Buttons);
        await message.PressAsync("Delete");
        await app.WaitForAsync("probe note: dialog: message Delete");

        var alert = await app.App.WaitForDialogAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Contains("The order went out.", alert.Text, StringComparison.Ordinal);
        await alert.PressAsync(alert.Buttons.Single());
        await app.WaitForAsync("probe note: dialog: alert closed");

        var cancel = await app.App.WaitForDialogAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(2, cancel.Buttons.Count);
        await cancel.PressAsync(cancel.Buttons[0]);
        await app.WaitForAsync("probe note: dialog: confirm Cancel");
        var ok = await app.App.WaitForDialogAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await ok.PressAsync(ok.Buttons[1]);
        await app.WaitForAsync("probe note: dialog: confirm OK");

        // The prompt is a window of its own over the app's, a dialog to AT-SPI: Return accepts the default text, Escape
        // cancels.
        var prompt = await app.App.WaitForDialogAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Contains("Name the order:", prompt.Text, StringComparison.Ordinal);
        XTest.Press(display, "Return");
        await app.WaitForAsync("probe note: dialog: prompt \"Order 7\"");
        _ = await app.App.WaitForDialogAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        XTest.Press(display, "Escape");
        await app.WaitForAsync("probe note: dialog: prompt cancelled");

        app.RequestClose();
        Assert.Equal(0, await app.WaitForExitAsync());
    }

    /// <summary>A real right click in the window's middle, and the milliseconds until the menu's window is shown.</summary>
    private static async Task<double> OpenAsync(ProbeApp app, string display, nuint window, int windows)
    {
        // From the press, which on Linux brings the page's contextmenu event: the click's events go without XTEST's delay.
        var started = Stopwatch.GetTimestamp();
        XTest.ClickMiddle(display, window, button: 3, delay: 0);
        var limit = started + (Stopwatch.Frequency * 5);
        while (Stopwatch.GetTimestamp() < limit)
        {
            if (app.WindowCount() > windows)
            {
                return Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            }

            await Task.Delay(1);
        }

        Assert.Fail($"The right click showed no menu within 5 s; the log:\n{app.Log()}");
        return 0;
    }

    /// <summary>Waits for the page's note to have been logged <paramref name="count"/> times; a failure lists the menu notes.</summary>
    private static async Task NoteCountAsync(ProbeApp app, string note, int count)
    {
        try
        {
            await Waits.UntilAsync(
                () => Regex.Count(app.Log(), "probe note: " + Regex.Escape(note) + "$", RegexOptions.Multiline) >= count,
                Patience,
                $"{count} \"{note}\" notes");
        }
        catch (Xunit.Sdk.FailException timeout)
        {
            var notes = Regex.Matches(app.Log(), @"probe note: (menu: [^\n]*)").Select(match => match.Groups[1].Value);
            throw new Xunit.Sdk.XunitException($"{timeout.Message} The page's menu notes: {string.Join(", ", notes)}.");
        }
    }
}
