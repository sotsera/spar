using System.Diagnostics;
using System.Runtime.Versioning;
using Spar.Testing;

namespace Spar.WindowTests;

/// <summary>
/// The Windows taskbar button for real, in the guest's user session (decision "M3f's decide-first questions", items 5
/// and 11, and "M3f: the system-services spike's proposals", item 6): WindowHost's Production executable shows 40 %
/// progress and a badge of 3 once Explorer made its button, every call taken (no HRESULT in the log), the page hears its
/// window can show them, and after Explorer restarts the window puts both on the new button. Only in Windows Sandbox:
/// Explorer restarts, and test windows elsewhere have no button.
/// </summary>
[Trait(SandboxLane.Trait, "UserSession")]
[Collection(nameof(UserSessionCollection))]
[SupportedOSPlatform("windows10.0.17763")]
public sealed class TaskbarRealTests
{
    private const string Shown = "taskbar: window main: progress 40 %, badge 3";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static SparWaitForOptions Attached => new() { State = SparWaitForState.Attached };

    [Fact(Explicit = true)]
    public async Task Progress_and_a_badge_show_on_the_button_and_come_back_after_Explorer_restarts()
    {
        SandboxLane.SkipUnlessUserSession();
        await using var app = await SparBlackBox.LaunchAsync(Projects.WindowHost, cancellationToken: Token);
        await WaitForLogAsync(app, "taskbar: window main's button made", 1);

        await app.Window.GetByRole(SparRole.Button, new() { Name = "Show progress", Exact = true }).InvokeAsync();
        await app.Window.GetByText("Taskbar: progress shown, available", new() { Exact = true }).WaitForAsync(Attached);
        await WaitForLogAsync(app, Shown, 1);

        var restarted = TrayRealTests.RestartExplorer();
        await WaitForLogAsync(app, "taskbar: window main's button made again", 1);
        await WaitForLogAsync(app, Shown, 2);

        Assert.DoesNotContain("(0x", Lines(app, "taskbar: "), StringComparison.Ordinal);
        Assert.Equal(0, await app.CloseAsync(Token));
        SandboxLane.Note($"Taskbar: 40 % and a badge of 3 on the button, set again after Explorer restarted in {restarted} ms");
    }

    private static async Task WaitForLogAsync(SparBlackBoxApp app, string text, int times)
    {
        var started = Stopwatch.GetTimestamp();
        while (Count(Read(app), text) < times)
        {
            Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(20), $"The log has '{text}' fewer than {times} times after 20 s:\n{Read(app)}");
            await Task.Delay(100, Token);
        }
    }

    private static int Count(string log, string text)
    {
        var count = 0;
        for (var at = log.IndexOf(text, StringComparison.Ordinal); at >= 0; at = log.IndexOf(text, at + text.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static string Lines(SparBlackBoxApp app, string text) =>
        string.Join('\n', Read(app).Split('\n').Where(line => line.Contains(text, StringComparison.Ordinal)));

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
