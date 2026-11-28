using Microsoft.Extensions.DependencyInjection;
using Spar.Hosting;
using Spar.Testing;
using static Spar.Testing.SparAssertions;

namespace Spar.WindowTests;

/// <summary>
/// Capture protection in real windows (<c>docs/app-model.md</c> 6.7): WindowHost's kind <c>private</c> sets
/// <c>ProtectFromCapture()</c>, its page and the app's C# turn it on and off and hear whether it took effect, and the
/// page reads what the host last said. On Windows the window's display affinity is checked (<c>WDA_EXCLUDEFROMCAPTURE</c>);
/// that a screenshot leaves the window out is the Sandbox's check. On Linux it is never available.
/// </summary>
[Trait("Surface", "Window")]
public sealed class CaptureTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_protected_kind_starts_protected_and_the_page_and_CSharp_turn_it_off_and_on()
    {
        await using var host = await HostPage.OpenAsync();
        var windows = host.App.Services.GetRequiredService<IWindows>();
        _ = await windows.OpenAsync("private", "{}", Token);
        var window = await host.App.WindowAsync("private", cancellationToken: Token);
        await Expect(window.Page.GetByText("This window: /private")).ToBeVisibleAsync();
        var status = window.Page.GetByText("Capture:");
        var available = OperatingSystem.IsWindows();

        var mainAtStart = (await host.App.Window.NativeStateAsync()).CaptureExcluded;
        var privateAtStart = (await window.Window.NativeStateAsync()).CaptureExcluded;
        await Button(window, "Read the capture state").ClickAsync();
        await Expect(status).ToHaveTextAsync($"Capture: available {Lower(available)}, protected {Lower(available)}");
        await Button(window, "Allow capture").ClickAsync();
        await Expect(status).ToHaveTextAsync($"Capture: allow {(available ? "took effect" : "had no effect")}");
        var afterAllow = (await window.Window.NativeStateAsync()).CaptureExcluded;
        var fromCSharp = await windows.All.Single(w => w.Kind == "private").SetCaptureProtectionAsync(true);
        var afterCSharp = (await window.Window.NativeStateAsync()).CaptureExcluded;
        await Button(window, "Read the capture state").ClickAsync();
        await Expect(status).ToHaveTextAsync($"Capture: available {Lower(available)}, protected {Lower(available)}");
        await Button(host, "Protect from capture").ClickAsync();
        await Expect(host.Page.GetByText("Capture:")).ToHaveTextAsync($"Capture: protect {(available ? "took effect" : "had no effect")}");
        var mainAfter = (await host.App.Window.NativeStateAsync()).CaptureExcluded;

        Assert.False(mainAtStart);
        Assert.Equal((available, false, available, available, available), (privateAtStart, afterAllow, fromCSharp, afterCSharp, mainAfter));
        host.AssertClean();
    }

    private static string Lower(bool value) => value ? "true" : "false";

    private static SparLocator Button(SparAppWindow window, string name) =>
        window.Page.GetByRole(SparRole.Button, new() { Name = name, Exact = true });

    private static SparLocator Button(HostPage host, string name) =>
        host.Page.GetByRole(SparRole.Button, new() { Name = name, Exact = true });
}
