using System.Globalization;
using WireShapes.Tests;

namespace Spar.WindowTests;

/// <summary>
/// The window budget (decision "The window design, from the windows spike", item 2; plan, "Provisional budgets"): a
/// later window's first frame within 150 ms of <c>windows.open</c> on WebView2 and 300 ms on WebKitGTK, Release,
/// median. As the spike measured it: from the opener's page asking (stamped just before its <c>windows.open</c>) to the
/// new page's first frame (stamped two animation frames after its script ran), both on the pages' wall-clock-based
/// timer. The main window stays open, so every note is a later window; each note closes before the next opens. On
/// Windows a test's window has an InPrivate controller under a profile name of its own, which an app's window does not.
/// </summary>
public sealed partial class BudgetTests
{
    private const int LaterWindows = 21;

    [Fact]
    public async Task A_later_windows_first_frame_comes_after_windows_open()
    {
        await using var host = await HostPage.OpenAsync();
        var times = new List<double>();
        for (var index = 0; index < LaterWindows; index++)
        {
            await host.ClickAsync("Open a note");
            var note = await host.App.WindowAsync("note", index, Token);
            var firstFrame = await StampAsync(note.Page, "firstFrame");
            var asked = await StampAsync(host.Page, "openRequested");
            times.Add(firstFrame - asked);
            await note.Window.CloseAsync();
            await note.Window.Closed.WaitAsync(WindowSupport.WindowTeardown, Token);
        }

        Budgets.Record("A later window's first frame after windows.open", Budgets.Summary(times) + ", p95 " + P95(times));
        host.AssertClean();
    }

    /// <summary>A time the page stamped on <c>&lt;html&gt;</c> (<c>data-*</c>), once it is there.</summary>
    private static async Task<double> StampAsync(Spar.Testing.SparPage page, string name)
    {
        var limit = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            var text = await page.EvaluateAsync<string>($"document.documentElement.dataset.{name} ?? ''");
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var stamp))
            {
                return stamp;
            }

            Assert.True(DateTime.UtcNow < limit, $"The page stamped no {name}.");
            await Task.Delay(20, Token);
        }
    }
}
