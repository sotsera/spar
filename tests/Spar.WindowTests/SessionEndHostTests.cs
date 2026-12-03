using System.Collections.Concurrent;
using System.Diagnostics;
using Spar.Testing;
using static Spar.Testing.SparAssertions;
using static Spar.WindowTests.HostPage;

namespace Spar.WindowTests;

/// <summary>
/// The end of the OS session (plan section 5's required host tests), on the test's window and on WindowHost's
/// Production executable, on both hosts: Windows' <c>WM_QUERYENDSESSION</c> and <c>WM_ENDSESSION</c>, and on Linux
/// <c>SIGTERM</c> (the black box sends it; a test window takes the same path without the signal, which is the test
/// runner's). The window closes with its reason inside the session end, within 4 s however slow the guards are and at
/// once when they are quick; the last lines reach the log file even when the OS ends the process right after (found by
/// Windows Sandbox's real sign-out); and a renderer lost during the session end is neither reloaded nor waited for.
/// <para>
/// They are one class so that they never run at the same time as each other: every test window of a test process
/// shares one UI thread, and a held <c>WM_ENDSESSION</c> pumps that thread's messages inside its handler. A second
/// window's session end started meanwhile used to run inside the first one's (<c>docs/evidence/renderer-sharing</c>: a
/// quick session end held 3.0–3.1 s under another's); since M3d step 8 it joins the held one and its message returns at
/// once, before its window has closed, which the other tests' timings here do not expect. The rest of the suite runs
/// beside them: nothing else holds a message loop on that thread.
/// </para>
/// </summary>
public sealed class SessionEndHostTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Surface", "Window")]
    public async Task The_end_of_the_session_closes_the_window_with_its_reason_and_settles_its_calls()
    {
        var phases = new ConcurrentQueue<string>();
        await using var host = await HostPage.OpenAsync(options => options.WindowPhase = phases.Enqueue);
        var activity = host.Activity;
        await host.GuardAsync("keep");
        await host.ClickAsync("Start a long call");
        await host.WaitForRunningAsync(1);

        // The session end returns only once the window has closed and the services are disposed: the OS may end the
        // process when it does (Windows after WM_ENDSESSION, a session manager after SIGTERM's wait).
        Assert.True(await host.App.Window.EndSessionAsync());

        Assert.True(phases.Contains("closing"), "WM_ENDSESSION returned before the window's controller closed.");
        Assert.NotNull(activity.DisposedAt);
        Assert.Equal(0, await host.App.Window.Closed.WaitAsync(TimeSpan.FromSeconds(15), Token));

        // The page's guard ran with its reason, and its keep kept nothing; then the backend's.
        Assert.Equal(["close sessionEnd automated keep"], NotesOf(activity));
        Assert.Equal(CloseReason.SessionEnd, Assert.Single(activity.CloseRequests).Reason);
        Assert.Contains("cancelled hold", activity.Events);
        Assert.Equal(0, activity.Running);
    }

    [Fact]
    [Trait("Surface", "Window")]
    public async Task The_end_of_the_session_holds_the_message_under_four_seconds_however_slow_the_guards_and_the_cleanup()
    {
        var phases = new ConcurrentQueue<string>();
        await using var host = await HostPage.OpenAsync(options => options.WindowPhase = phases.Enqueue);
        var activity = host.Activity;
        await host.GuardAsync("slow");
        activity.BackendGuardDelay = TimeSpan.FromSeconds(5);
        activity.DisposeDelay = TimeSpan.FromSeconds(5);
        await host.ClickAsync("Start a slow call");
        await host.WaitForRunningAsync(1);

        var held = Stopwatch.StartNew();
        await host.App.Window.EndSessionAsync();
        held.Stop();

        // Page guard 2 s, backend guard the rest of 3 s, then the teardown and the disposal until 4 s: the message
        // returns with the disposal still running, as Windows may end the process from then on.
        var hold = Assert.Single(phases, phase => phase.StartsWith("session end held ", StringComparison.Ordinal));
        Results.Append("session-end.txt", $"slow guards and disposal: WM_ENDSESSION held {held.ElapsedMilliseconds} ms ({hold})");
        Assert.InRange(held.ElapsedMilliseconds, 3_500, 4_250);
        Assert.Null(activity.DisposedAt);
        Assert.Equal(["close sessionEnd automated slow"], NotesOf(activity));
        Assert.Equal(CloseReason.SessionEnd, Assert.Single(activity.CloseRequests).Reason);
        Assert.Equal(0, await host.App.Window.Closed.WaitAsync(TimeSpan.FromSeconds(15), Token));
        await Waits.UntilAsync(() => activity.DisposedAt is not null, TimeSpan.FromSeconds(10), "the slow disposal to finish");
    }

    [Fact]
    [Trait("Surface", "Window")]
    public async Task The_end_of_the_session_returns_as_soon_as_the_window_and_the_services_are_done()
    {
        await using var host = await HostPage.OpenAsync();
        var activity = host.Activity;

        var held = Stopwatch.StartNew();
        await host.App.Window.EndSessionAsync();
        held.Stop();

        Results.Append("session-end.txt", $"fast guards and disposal: WM_ENDSESSION held {held.ElapsedMilliseconds} ms");
        Assert.InRange(held.ElapsedMilliseconds, 0, 2_000);
        Assert.NotNull(activity.DisposedAt);
        Assert.Equal(0, await host.App.Window.Closed.WaitAsync(TimeSpan.FromSeconds(15), Token));
    }

    /// <summary>
    /// With several windows the session end runs once for the app: every window's page and backend guards are asked at
    /// the same time, each within the one budget, and the message is held once. Windows sends <c>WM_ENDSESSION</c> to
    /// each of the app's windows, so here a note's comes first; on Linux the signal reaches the app as a whole.
    /// </summary>
    [Fact]
    [Trait("Surface", "Window")]
    public async Task The_end_of_the_session_asks_every_windows_guards_at_once_and_holds_once_for_them_all()
    {
        var phases = new ConcurrentQueue<string>();
        await using var host = await HostPage.OpenAsync(options => options.WindowPhase = phases.Enqueue);
        var activity = host.Activity;
        await host.ClickAsync("Open a note");
        var first = await host.App.WindowAsync("note", cancellationToken: Token);
        await host.ClickAsync("Open a note");
        var second = await host.App.WindowAsync("note", 1, Token);
        // A note's page has its guard only once its bridge connected, which its params show; the DOM is there before.
        await Expect(first.Page.GetByText("This window: /note")).ToHaveTextAsync("""This window: /note {"text":"hello","n":1}""");
        await Expect(second.Page.GetByText("This window: /note")).ToHaveTextAsync("""This window: /note {"text":"hello","n":2}""");
        foreach (var page in new[] { host.Page, first.Page, second.Page })
        {
            await page.GetByLabel("Close guard").SelectOptionAsync("slow");
        }

        var held = Stopwatch.StartNew();
        await (OperatingSystem.IsWindows() ? first.Window : host.App.Window).EndSessionAsync();
        held.Stop();

        // Each page's slow guard had its 2 s side by side; one after another, the later ones would have had none.
        Results.Append("session-end.txt", $"three windows with slow guards: held {held.ElapsedMilliseconds} ms ({string.Join(", ", phases.Where(p => p.StartsWith("session end", StringComparison.Ordinal)))})");
        Assert.InRange(held.ElapsedMilliseconds, 1_500, 4_250);
        Assert.Equal(["main", "note", "note"], activity.CloseRequests.Select(request => request.Window).Order());
        var notes = NotesOf(activity);
        if (notes.Count != 3)
        {
            var file = Path.Combine(host.App.Folders.Logs, "app.log");
            var log = File.Exists(file) ? SessionLines(Read(file)) : "(no log)";
            Assert.Fail($"The page guards noted {notes.Count} of 3: {string.Join(" | ", notes)}. The host's log:{Environment.NewLine}{log}");
        }

        Assert.All(notes, note => Assert.Equal("close sessionEnd automated slow", note));
        Assert.All(activity.CloseRequests, request => Assert.Equal(CloseReason.SessionEnd, request.Reason));
        Assert.Single(phases, phase => phase.StartsWith("session end held ", StringComparison.Ordinal));
        await first.Window.Closed.WaitAsync(WindowSupport.WindowTeardown, Token);
        await second.Window.Closed.WaitAsync(WindowSupport.WindowTeardown, Token);
        Assert.Equal(0, await host.App.Window.Closed.WaitAsync(WindowSupport.WindowTeardown, Token));
    }

    /// <summary>
    /// A test process's windows share one UI thread. A second app's session end that starts while the first one's is
    /// held joins that hold: its message returns at once instead of pumping inside the first one's, and the first
    /// hold ends once both are done.
    /// </summary>
    [Fact]
    [Trait("Surface", "Window")]
    public async Task A_second_session_end_on_the_ui_thread_joins_the_held_one_instead_of_nesting_in_it()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "WM_ENDSESSION's hold is Windows' own; on Linux nothing is held on the main loop.");
        var firstPhases = new ConcurrentQueue<string>();
        var secondPhases = new ConcurrentQueue<string>();
        await using var first = await HostPage.OpenAsync(options => options.WindowPhase = firstPhases.Enqueue);
        await using var second = await HostPage.OpenAsync(options => options.WindowPhase = secondPhases.Enqueue);
        var secondActivity = second.Activity;
        await first.GuardAsync("slow");

        var held = Stopwatch.StartNew();
        var ending = first.App.Window.EndSessionAsync();
        await Task.Delay(500, Token);
        var joined = Stopwatch.StartNew();
        await second.App.Window.EndSessionAsync();
        joined.Stop();
        await ending;
        held.Stop();

        Results.Append("session-end.txt", $"a second session end during a held one: returned after {joined.ElapsedMilliseconds} ms; the first held {held.ElapsedMilliseconds} ms");
        Assert.InRange(joined.ElapsedMilliseconds, 0, 1_000);
        Assert.InRange(held.ElapsedMilliseconds, 1_500, 4_250);
        Assert.Single(firstPhases, phase => phase.StartsWith("session end held ", StringComparison.Ordinal));
        Assert.Single(secondPhases, phase => phase.StartsWith("session end held ", StringComparison.Ordinal));
        Assert.NotNull(secondActivity.DisposedAt);
        Assert.Equal(0, await second.App.Window.Closed.WaitAsync(WindowSupport.WindowTeardown, Token));
        Assert.Equal(0, await first.App.Window.Closed.WaitAsync(WindowSupport.WindowTeardown, Token));
    }

    [Fact]
    [Trait("Surface", "BlackBox")]
    public async Task The_session_ends_last_lines_are_in_the_log_when_the_OS_ends_the_process_right_after()
    {
        WindowSupport.SkipUnlessBlackBox();
        await using var app = await SparBlackBox.LaunchAsync(Projects.WindowHost, cancellationToken: Token);

        Assert.True(await app.Automation.EndSessionAsync(app.ProcessId, Token));
        app.Kill();
        Assert.True(await app.WaitForProcessTreeExitAsync());

        var log = Read(app.LogFile);
        Assert.Contains("session ending", log, StringComparison.Ordinal);
        Assert.Matches(@"session end: window closed[^\n]*; (WM_ENDSESSION|SIGTERM) held \d+ ms", log);
        Results.Append("session-end.txt", "black-box session end then kill: the last line was in the log");
    }

    /// <summary>
    /// The page's guard would hold the session end for 2 s; its renderer is ended 300 ms in. The page is gone, so once
    /// WebView2 reports it the close goes on without its answer and without waiting for its close work, and nothing
    /// is reloaded. How soon WebView2 reports it depends on the machine's load (11–872 ms after the kill in a
    /// solution-wide run), so the test checks what the host did after the report, by its log's times, not the
    /// message's whole hold. Before, the hold waited out the page's 2 s and the close work's 1 s: about 3.0 s.
    /// </summary>
    [Fact]
    [Trait("Surface", "Window")]
    public async Task A_renderer_lost_during_the_session_end_is_neither_reloaded_nor_waited_for()
    {
        var phases = new ConcurrentQueue<string>();
        await using var host = await HostPage.OpenAsync(options => options.WindowPhase = phases.Enqueue);
        await host.GuardAsync("slow");
        var renderers = await host.App.Window.RendererProcessesAsync();
        Assert.NotEmpty(renderers);

        var held = Stopwatch.StartNew();
        var ending = host.App.Window.EndSessionAsync();
        await Task.Delay(300, Token);
        foreach (var id in renderers)
        {
            using var renderer = Process.GetProcessById(id);
            renderer.Kill();
        }

        var killed = held.ElapsedMilliseconds;
        await ending;
        held.Stop();
        Assert.Equal(0, await host.App.Window.Closed.WaitAsync(TimeSpan.FromSeconds(15), Token));
        var file = Path.Combine(host.App.Folders.Logs, "app.log");
        await Waits.UntilAsync(() => File.Exists(file) && Read(file).Contains("during shutdown", StringComparison.Ordinal), TimeSpan.FromSeconds(5), "the lost renderer in the log");
        var log = Read(file);
        var lost = Since(log, "during shutdown");
        // At session end the window stays until the message returns, so the page's part ends when the controller closes.
        var closed = Since(log, "controller closed|window destroyed");
        Results.Append("session-end.txt", $"renderer test: renderer ended at {killed} ms, seen lost at {lost:0} ms, controller closed at {closed:0} ms (host's log, from 'session ending'); WM_ENDSESSION held {held.ElapsedMilliseconds} ms");

        // From the report of the lost renderer to the controller's close, nothing waits for the page.
        var context = $"WM_ENDSESSION held {held.ElapsedMilliseconds} ms. The host's log:{Environment.NewLine}{SessionLines(log)}";
        Assert.True(lost >= 0 && closed >= 0, context);
        Assert.True(closed - lost < 500, context);
        Assert.Matches(@"closed \((renderer exited|web process ended)\)", log);
        Assert.DoesNotContain("did not answer within", log, StringComparison.Ordinal);
        Assert.DoesNotContain("page close work timed out", log, StringComparison.Ordinal);
        Assert.DoesNotContain("renderer reloaded", log, StringComparison.Ordinal);
        Assert.DoesNotContain("browser recreated", log, StringComparison.Ordinal);
        Assert.DoesNotContain(phases, phase => phase.Contains("renderer reloaded", StringComparison.Ordinal));
    }

    /// <summary>
    /// Milliseconds from the host's "session ending" line to the first line containing <paramref name="marker"/>, by
    /// the lines' own times (<c>2026-11-19T13:18:16.645Z INFO …</c>), or -1 when either is missing.
    /// </summary>
    private static double Since(string log, string marker)
    {
        var lines = log.Split('\n');
        var start = lines.FirstOrDefault(line => line.Contains("session ending", StringComparison.Ordinal));
        var end = lines.FirstOrDefault(line => System.Text.RegularExpressions.Regex.IsMatch(line, marker));
        if (start is null || end is null || !TryTime(start, out var from) || !TryTime(end, out var to))
        {
            return -1;
        }

        return (to - from).TotalMilliseconds;
    }

    private static bool TryTime(string line, out DateTimeOffset time)
    {
        var space = line.IndexOf(' ', StringComparison.Ordinal);
        return DateTimeOffset.TryParse(space > 0 ? line[..space] : line, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out time);
    }

    /// <summary>The host's lines from the session end's start on, the part a slow session end is explained by.</summary>
    private static string SessionLines(string log)
    {
        var start = log.IndexOf("session ending", StringComparison.Ordinal);
        if (start < 0)
        {
            return log;
        }

        var lineStart = log.LastIndexOf('\n', start) + 1;
        return log[lineStart..];
    }

    private static string Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
