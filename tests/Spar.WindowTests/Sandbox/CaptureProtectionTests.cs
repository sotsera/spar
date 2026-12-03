using System.Runtime.Versioning;
using Spar.Testing;

namespace Spar.WindowTests;

/// <summary>
/// Capture protection as a screenshot sees it, on WindowHost's Production executable in the guest's user session
/// (<c>docs/app-model.md</c> 6.7): with <c>--capture-protected</c> its main window has <c>ProtectFromCapture()</c>,
/// and a screenshot of the screen shows what is behind the window, not its white page; once the page allows capture,
/// the page is in the screenshot. The share of white pixels on a grid inside the window's frame tells the two apart
/// (the guest's wallpaper is a photograph).
/// </summary>
[Trait(SandboxLane.Trait, "UserSession")]
[Collection(nameof(UserSessionCollection))]
[SupportedOSPlatform("windows10.0.17763")]
public sealed class CaptureProtectionTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task A_protected_window_is_left_out_of_a_screenshot_until_its_page_allows_capture()
    {
        SandboxLane.SkipUnlessUserSession();
        await using var app = await SparBlackBox.LaunchAsync(Projects.WindowHost, options => options.Arguments.Add("--capture-protected"), Token);
        await app.Window.GetByText("Ready", new() { Exact = true }).WaitForAsync();
        var bounds = (await app.Window.PartsAsync()).Bounds;

        await SandboxLane.EvidenceAsync(app, "capture-protected");
        var protectedShare = WhiteShare("capture-protected", bounds);
        await app.Window.GetByRole(SparRole.Button, new() { Name = "Allow capture", Exact = true }).InvokeAsync();
        // The page's status line is below the window's fold, where text is not visible to wait for: the screenshot is
        // read again until the page shows, at most 5 s.
        var allowedShare = 0.0;
        for (var attempt = 0; attempt < 10 && allowedShare < 0.3; attempt++)
        {
            await Task.Delay(500, Token);
            await SandboxLane.EvidenceAsync(app, "capture-allowed");
            allowedShare = WhiteShare("capture-allowed", bounds);
        }

        SandboxLane.Note($"Capture protection: white share inside the window {protectedShare:P0} protected, {allowedShare:P0} allowed");
        Assert.InRange(protectedShare, 0, 0.05);
        Assert.InRange(allowedShare, 0.3, 1);
    }

    /// <summary>The share of pure white pixels on a 20 × 20 grid inside the window's frame, in the saved screenshot.</summary>
    private static double WhiteShare(string name, ScreenRect bounds)
    {
        var png = File.ReadAllBytes(Path.Combine(TestArtifacts.Results("Spar.WindowTests"), "sandbox", name + ".png"));
        var width = bounds.Right - bounds.Left;
        var height = bounds.Bottom - bounds.Top;
        var white = 0;
        for (var row = 0; row < 20; row++)
        {
            for (var column = 0; column < 20; column++)
            {
                var x = bounds.Left + (width * (2 + column) / 24);
                var y = bounds.Top + (height * (2 + row) / 24);
                if (Png.Pixel(png, x, y) == (255, 255, 255))
                {
                    white++;
                }
            }
        }

        return white / 400.0;
    }
}
