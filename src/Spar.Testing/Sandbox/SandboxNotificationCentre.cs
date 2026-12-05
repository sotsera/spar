using System.Diagnostics;
using System.Runtime.Versioning;
using Windows.Win32;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Spar.Testing;

/// <summary>
/// Real clicks on a toast in the guest's notification centre, for the Sandbox checks of notifications (Spar.WindowTests
/// and the Notebook's install tests). Neither the banner nor the centre is visible to UI Automation from the test's
/// process (the registration spike, <c>docs/evidence/registration/RESULTS.md</c>), so the centre is opened with Win+N
/// and the newest toast is clicked by its place from the screen's right edge, as the spike measured it on the guest's
/// 1520 x 823 screen.
/// </summary>
[SupportedOSPlatform("windows10.0.17763")]
internal static class SandboxNotificationCentre
{
    // The newest toast in the open centre, from the screen's right edge and top.
    private const int BodyFromRight = 220;
    private const int BodyTop = 160;
    private const int ChevronFromRight = 272;
    private const int ChevronTop = 116;
    private const int ButtonFromRight = 180;
    private const int ButtonTop = 217;
    private const int ClearAllFromRight = 61;
    private const int ClearAllTop = 32;

    /// <summary>
    /// Opens the centre and clicks the newest toast's body, or its chevron and then its first button; a screenshot of
    /// each state goes to <paramref name="evidence"/>. Returns a clock started at the click.
    /// </summary>
    public static async Task<Stopwatch> ClickNewestAsync(bool button, string evidence, CancellationToken cancellationToken)
    {
        SandboxGuest.EnsureUserSession("send real input");
        var width = PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXSCREEN);
        await Task.Delay(2_000, cancellationToken);
        RealInput.Press("Meta+n");
        await Task.Delay(2_000, cancellationToken);
        Screen(evidence, "toast-centre");
        if (button)
        {
            RealInput.Click(width - ChevronFromRight, ChevronTop);
            await Task.Delay(1_500, cancellationToken);
            Screen(evidence, "toast-expanded");
            RealInput.Click(width - ButtonFromRight, ButtonTop);
        }
        else
        {
            RealInput.Click(width - BodyFromRight, BodyTop);
        }

        var clock = Stopwatch.StartNew();
        await Task.Delay(500, cancellationToken);
        Screen(evidence, button ? "toast-button-clicked" : "toast-body-clicked");
        return clock;
    }

    /// <summary>Closes the centre, then opens it again to clear every toast, so the next toast is the newest.</summary>
    public static async Task ClearAsync(CancellationToken cancellationToken)
    {
        SandboxGuest.EnsureUserSession("send real input");
        RealInput.Press("Escape");
        await Task.Delay(1_000, cancellationToken);
        RealInput.Press("Meta+n");
        await Task.Delay(2_000, cancellationToken);
        RealInput.Click(PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXSCREEN) - ClearAllFromRight, ClearAllTop);
        await Task.Delay(1_000, cancellationToken);
        RealInput.Press("Escape");
    }

    private static void Screen(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        ScreenCapture.Save(Path.Combine(folder, name + ".png"));
    }
}
