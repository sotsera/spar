using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Spar.Testing;
using static Spar.WindowTests.FocusAndDialogTests;

namespace Spar.WindowTests;

/// <summary>
/// Real toasts in the guest's user session (<c>docs/app-model.md</c> 3.26; decision "M4b's decide-first questions",
/// item 5): WindowHost's Production executable, declaring <c>spar.Notifications()</c>, shows a toast from its page, and
/// a real click on it in the notification centre reaches the app's <c>OnNotification</c>:
/// <list type="bullet">
/// <item>while the app runs, through the COM activator it registered at start;</item>
/// <item>after it ended, through COM starting the executable with <c>-ToastActivated</c>, the click its first.</item>
/// </list>
/// Only in Windows Sandbox: a toast and the keys behind it are registrations in the user's profile, so the app runs
/// against the guest's own <c>LOCALAPPDATA</c> (the host shows no toast for a moved one). Neither the banner nor the
/// centre is visible to UI Automation from the runner's process (the registration spike), so the test opens the centre
/// with Win+N and clicks the newest toast by its place from the screen's right edge, as the spike measured it.
/// </summary>
[Trait(SandboxLane.Trait, "UserSession")]
[Collection(nameof(UserSessionCollection))]
[SupportedOSPlatform("windows10.0.17763")]
public sealed partial class NotificationRealTests
{
    // The newest toast in the open centre, from the screen's right edge and top (the spike's 1520 x 823 screen).
    private const int BodyFromRight = 220;
    private const int BodyTop = 160;
    private const int ChevronFromRight = 272;
    private const int ChevronTop = 116;
    private const int ButtonFromRight = 180;
    private const int ButtonTop = 217;
    private const int ClearAllFromRight = 61;
    private const int ClearAllTop = 32;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string GuestLocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    [Fact(Explicit = true)]
    public async Task A_click_on_the_toast_reaches_the_running_app()
    {
        SandboxLane.SkipUnlessUserSession();
        using var log = new GuestLog("toast-running");
        await using var app = await SparBlackBox.LaunchAsync(Projects.WindowHost, o => o.LocalAppData = GuestLocalAppData, Token);
        await app.Window.GetByText("Ready", new() { Exact = true }).WaitForAsync();

        await ShowAsync(app);
        var clsid = ToastActivatorId.For(Projects.WindowHost.AppId);
        using (var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\AppUserModelId\{Projects.WindowHost.AppId}"))
        {
            Assert.NotNull(key);
            Assert.Equal(clsid, Guid.Parse((string)key.GetValue("CustomActivator")!));
            SandboxLane.Note($"Toasts: the AppUserModelId key names {key.GetValue("DisplayName")}, icon {key.GetValue("IconUri")}, activator {clsid:B}");
        }

        using (var server = Registry.CurrentUser.OpenSubKey($@"Software\Classes\CLSID\{clsid:B}\LocalServer32"))
        {
            Assert.EndsWith(ToastActivatorId.Argument, (string)server!.GetValue(null)!, StringComparison.Ordinal);
        }

        await Task.Delay(3_000, Token);
        await SandboxLane.EvidenceAsync(app, "toast-banner");

        var clicked = await OpenCentreAndClickAsync(button: false);
        await BlackBoxLog.UntilLoggedAsync(app, "window host notification: hello/- first=False", Token);
        SandboxLane.Note($"Toasts: a click on the body reached the running app (its log line {clicked.ElapsedMilliseconds} ms after the click)");
        ClearCentre();
    }

    [Fact(Explicit = true)]
    public async Task A_click_on_the_toast_s_button_starts_the_app_that_ended()
    {
        SandboxLane.SkipUnlessUserSession();
        using var log = new GuestLog("toast-ended");
        var name = Path.GetFileNameWithoutExtension(Projects.WindowHost.ExecutablePath);
        var logFile = "";
        await using (var app = await SparBlackBox.LaunchAsync(Projects.WindowHost, o => o.LocalAppData = GuestLocalAppData, Token))
        {
            await app.Window.GetByText("Ready", new() { Exact = true }).WaitForAsync();
            await ShowAsync(app);
            logFile = app.LogFile;
        }

        Assert.Empty(Process.GetProcessesByName(name));
        try
        {
            var clock = await OpenCentreAndClickAsync(button: true);
            await UntilAsync(async () => (await ReadAsync(logFile)).Contains("window host notification: hello/open first=True", StringComparison.Ordinal),
                "the app COM started logged the click on the button", seconds: 30);
            var started = Process.GetProcessesByName(name);
            Assert.Single(started);
            SandboxLane.Note($"Toasts: a click on the button started the app that had ended (its log line {clock.ElapsedMilliseconds} ms after the click), the click its first");
        }
        finally
        {
            ClearCentre();
            foreach (var process in Process.GetProcessesByName(name))
            {
                // Started by COM for this test, not by the fixture: ended here.
                process.Kill();
                process.WaitForExit(10_000);
            }
        }
    }

    /// <summary>The page's button shows the toast; the page reports the call's success.</summary>
    private static async Task ShowAsync(SparBlackBoxApp app)
    {
        await app.Window.GetByRole(SparRole.Button, new() { Name = "Show a notification", Exact = true }).InvokeAsync(new() { Timeout = 30_000 });

        // The page's status line, once it holds the call's outcome: on a failure the test shows what the page said.
        var status = app.Window.GetByText("Notification: ");
        var said = "";
        await UntilAsync(async () =>
        {
            said = (await status.AllNamesAsync()).FirstOrDefault() ?? "";
            return said.Length > 0 && said != "Notification: not shown";
        }, "the page reported the notification's outcome", seconds: 30);
        if (said != "Notification: shown")
        {
            await SandboxLane.EvidenceAsync(app, "toast-not-shown");
            Assert.Fail($"The page says \"{said}\". The app's log:{Environment.NewLine}{await ReadAsync(app.LogFile)}");
        }
    }

    /// <summary>
    /// Opens the notification centre and clicks the newest toast's body, or its chevron and then its one button; a clock
    /// started at the click.
    /// </summary>
    private static async Task<Stopwatch> OpenCentreAndClickAsync(bool button)
    {
        var width = GetSystemMetrics(0);
        SandboxLane.Note($"Toasts: the screen is {width} x {GetSystemMetrics(1)}");
        await Task.Delay(2_000, Token);
        RealInput.Press("Meta+n");
        await Task.Delay(2_000, Token);
        Screen("toast-centre");
        if (button)
        {
            RealInput.Click(width - ChevronFromRight, ChevronTop);
            await Task.Delay(1_500, Token);
            Screen("toast-expanded");
            RealInput.Click(width - ButtonFromRight, ButtonTop);
        }
        else
        {
            RealInput.Click(width - BodyFromRight, BodyTop);
        }

        var clock = Stopwatch.StartNew();
        await Task.Delay(500, Token);
        Screen(button ? "toast-button-clicked" : "toast-body-clicked");
        return clock;
    }

    /// <summary>Closes the centre, then opens it again to clear every toast, so the next test's toast is the newest.</summary>
    private static void ClearCentre()
    {
        RealInput.Press("Escape");
        Thread.Sleep(1_000);
        RealInput.Press("Meta+n");
        Thread.Sleep(2_000);
        RealInput.Click(GetSystemMetrics(0) - ClearAllFromRight, ClearAllTop);
        Thread.Sleep(1_000);
        RealInput.Press("Escape");
    }

    private static void Screen(string name) =>
        ScreenCapture.Save(Path.Combine(TestArtifacts.Results("Spar.WindowTests"), "sandbox", name + ".png"));

    private static async Task<string> ReadAsync(string file)
    {
        if (!File.Exists(file))
        {
            return "";
        }

        using var log = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return await log.ReadToEndAsync(Token);
    }

    /// <summary>Copies the app's log, in the guest's own folder, to the results when the test ends, whatever its outcome.</summary>
    private sealed class GuestLog(string name) : IDisposable
    {
        public void Dispose()
        {
            var log = Path.Combine(GuestLocalAppData, Projects.WindowHost.AppId, "logs", "app.log");
            if (File.Exists(log))
            {
                var folder = Path.Combine(TestArtifacts.Results("Spar.WindowTests"), "sandbox");
                Directory.CreateDirectory(folder);
                using var source = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var copy = File.Create(Path.Combine(folder, name + ".app.log"));
                source.CopyTo(copy);
            }
        }
    }

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);
}
