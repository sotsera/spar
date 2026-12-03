using System.Diagnostics;
using System.Runtime.Versioning;
using Spar.Testing;

namespace Spar.WindowTests;

/// <summary>
/// Windows' printing for real in the guest's user session (decisions "M3f's decide-first questions", items 4 and 11,
/// and "M3f: the system-services spike's proposals", items 8 and 10), on WindowHost's Production executable. The guest
/// has no printer (the spike could add none), and there the print dialog would open empty under Windows' own "install a
/// printer?" box, which only Yes or No closes (the first run of this test); so the page's <c>print.show()</c> and its
/// <c>window.print()</c> answer <c>noPrinter</c> without a dialog. The dialog after a real choice on a real printer is
/// a check that needs the user at the PC.
/// </summary>
[Trait(SandboxLane.Trait, "UserSession")]
[Collection(nameof(UserSessionCollection))]
[SupportedOSPlatform("windows10.0.17763")]
public sealed class PrintRealTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static SparWaitForOptions Attached => new() { State = SparWaitForState.Attached, Timeout = 10_000 };

    [Fact(Explicit = true)]
    public async Task Without_a_printer_print_show_and_window_print_answer_no_printer_and_show_no_dialog()
    {
        SandboxLane.SkipUnlessUserSession();
        await using var app = await SparBlackBox.LaunchAsync(Projects.WindowHost, cancellationToken: Token);
        await app.Window.GetByText("Ready", new() { Exact = true }).WaitForAsync();
        await app.Window.ActivateAsync();
        await app.Window.PressAsync("End");
        var button = (string name) => app.Window.GetByRole(SparRole.Button, new() { Name = name, Exact = true });

        var asked = Stopwatch.StartNew();
        await button("Print the page").ClickAsync();
        await app.Window.GetByText("Printing: no printer", new() { Exact = true }).WaitForAsync(Attached);
        var answeredAfter = asked.ElapsedMilliseconds;
        Assert.False(await PrintDialogShownAsync(app));

        await button("Window print").ClickAsync();
        await app.Window.GetByText("Printing: window.print() returned", new() { Exact = true }).WaitForAsync(Attached);
        await WaitForLogAsync(app, "Printing (print) in window main: no printer.", times: 2);
        Assert.False(await PrintDialogShownAsync(app));

        Assert.Equal(0, await app.CloseAsync(Token));
        SandboxLane.Note($"Printing: no printer in the guest; print.show() answered noPrinter in {answeredAfter} ms, window.print() too, with no dialog");
    }

    /// <summary>Whether the app's process shows a dialog box titled "Print".</summary>
    private static async Task<bool> PrintDialogShownAsync(SparBlackBoxApp app) =>
        (await app.Window.TopLevelWindowsAsync()).Any(window => window.ClassName == "#32770" && window.Title == "Print");

    private static async Task WaitForLogAsync(SparBlackBoxApp app, string text, int times)
    {
        var started = Stopwatch.GetTimestamp();
        while (Read(app).Split(text).Length - 1 < times)
        {
            Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(15), $"The log has '{text}' fewer than {times} times:\n{Read(app)}");
            await Task.Delay(100, Token);
        }
    }

    private static string Read(SparBlackBoxApp app)
    {
        if (!File.Exists(app.LogFile))
        {
            return "";
        }

        using var stream = new FileStream(app.LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
