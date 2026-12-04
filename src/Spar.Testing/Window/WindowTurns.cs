namespace Spar.Testing;

/// <summary>
/// One test's windows at a time on Linux (decision "The Linux test host runs window tests one at a time"). A Linux test
/// process shows every window on one private Xvfb, with one X focus and one pointer and no window manager: a window
/// that another test shows takes the focus, and its input can land between another test's press and release. Tests run
/// side by side lost clicks and closed each other's menus (a menu closes when its window loses the focus), so a test
/// that starts an app on the Window surface first waits for its turn, and keeps it until the teardown hook ends the test:
/// the windows of two tests are never on the display at once, and a test that closes its app and starts it again keeps
/// its turn. The test's other apps share its turn. Tests run in parallel otherwise: only the wait for a turn is serial.
/// <para>
/// Only a test the hook names takes a turn: an app a fixture starts belongs to no test, and its turn would never end
/// while the tests that use it wait for theirs. Windows hosts need no turns: their test windows take no focus.
/// </para>
/// </summary>
internal static class WindowTurns
{
    private static readonly Lock Gate = new();
    private static readonly List<(string Test, TaskCompletionSource Turn)> Waiting = [];
    private static string? s_holder;

    /// <summary>
    /// Completes when the current test may show its windows: at once off Linux, outside a test the hook names, and while
    /// the test already has its turn; otherwise once the tests before it ended.
    /// </summary>
    public static Task EnterAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux() || SparTestCleanup.CurrentTest() is not { } test)
        {
            return Task.CompletedTask;
        }

        TaskCompletionSource turn;
        lock (Gate)
        {
            if (s_holder is null || s_holder == test)
            {
                s_holder = test;
                return Task.CompletedTask;
            }

            turn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Waiting.Add((test, turn));
        }

        return WaitAsync(test, turn, cancellationToken);
    }

    /// <summary>The hook ended <paramref name="test"/>: its turn, or its place in the queue, goes to the next test.</summary>
    public static void Leave(string test)
    {
        lock (Gate)
        {
            // A wait the test left behind (it ended while an app of it was still waiting) never takes a turn.
            foreach (var turn in Remove(test))
            {
                turn.TrySetCanceled();
            }

            if (s_holder != test)
            {
                return;
            }

            s_holder = Waiting.Count > 0 ? Waiting[0].Test : null;
            if (s_holder is null)
            {
                return;
            }

            // The first test in the queue, with every wait of its own: its apps may start at once.
            foreach (var turn in Remove(s_holder))
            {
                turn.TrySetResult();
            }
        }
    }

    /// <summary>The waits of <paramref name="test"/>, taken out of the queue (under the gate).</summary>
    private static List<TaskCompletionSource> Remove(string test)
    {
        var turns = Waiting.Where(waiting => waiting.Test == test).Select(waiting => waiting.Turn).ToList();
        Waiting.RemoveAll(waiting => waiting.Test == test);
        return turns;
    }

    private static async Task WaitAsync(string test, TaskCompletionSource turn, CancellationToken cancellationToken)
    {
        try
        {
            await turn.Task.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            lock (Gate)
            {
                // Given the turn as the wait was cancelled: the test still has it, and its end passes it on.
                Waiting.RemoveAll(waiting => waiting.Turn == turn);
            }

            throw;
        }
    }
}
