using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Spar.Hosting;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace Spar.Windows;

/// <summary>
/// The two-stage close of each of the app's windows (decision "Two-stage close"; <c>docs/app-model.md</c> 6.11): first
/// the windows that close before it (the main window's others, a window's own modals; <c>AppWindow.Family.cs</c>), each
/// through its own request, then the page's guards, then the backend's with the window's kind in the request, each
/// closing, keeping or asking, one native confirmation per ask, and the teardown only for an approved request. A
/// second request joins the open one. When Windows ends the session (<c>WM_ENDSESSION</c>
/// with <c>TRUE</c>) the close is a non-cancellable, best-effort phase within 4 s of the message's start (decision
/// "Window tests: closing, session-end budget, test theme and any-character keys"): the page's guard gets at most 2 s
/// and shares 3 s with the backend's, nothing asks or keeps, then the teardown and the owner's last work (an app
/// disposes its services) until 4 s; then the window procedure returns, whatever is left, since Windows may end the
/// process once it has. With several windows the session end runs once, through the main window, and every window's
/// page hears it within the same budget.
/// </summary>
internal sealed partial class AppWindow
{
    /// <summary>The page's guard at session end: at most 2 s, so the backend's always has at least one of the 3 s.</summary>
    private const int SessionEndPageMilliseconds = 2_000;

    /// <summary>The guards at session end, page and backend together.</summary>
    private const int SessionEndGuardsMilliseconds = CloseGuard.SessionEndDeadlineMilliseconds;

    /// <summary>How long <c>WM_ENDSESSION</c> is held at most, from its start: guards, teardown and the services' disposal.</summary>
    private const int SessionEndMilliseconds = 4_000;

    /// <summary>A message of the window's own (<c>WM_APP + 0x51</c>): destroy it once <c>WM_ENDSESSION</c> has returned.</summary>
    private const uint DestroyAfterSessionEnd = 0x8000 + 0x51;

    /// <summary>The open close request, which a second one joins.</summary>
    private Task<CloseReport>? _closeRequest;

    /// <summary>1 while a Ctrl+C's <c>WM_CLOSE</c> is on its way: it closes as the app's own close, never to the tray.</summary>
    private int _consoleClose;

    /// <summary>
    /// A close request (UI thread): <see cref="CloseReason.User"/> for the close button and Alt+F4, or a window test's
    /// request with its reason and mode. <paramref name="questions"/> answers what would otherwise be a native dialog.
    /// A request while one is open joins it; during the teardown there is nothing left to ask.
    /// </summary>
    public Task<CloseReport> RequestCloseAsync(CloseReason reason, bool automated, ICloseQuestions? questions)
    {
        if (_state == State.Closing)
        {
            return Task.FromResult(new CloseReport(closed: true, null, false));
        }

        if (reason == CloseReason.User && HidesToTray())
        {
            return Task.FromResult(new CloseReport(closed: false, null, false));
        }

        if (_closeRequest is { IsCompleted: false } open)
        {
            _log.Step("close requested again: it joins the open request");
            return open;
        }

        var request = reason == CloseReason.SessionEnd
            ? SessionEndAsync(Stopwatch.GetTimestamp(), automated)
            : CloseRequestedAsync(reason, automated, questions);
        _closeRequest = request;
        return request;
    }

    /// <summary>
    /// The parent console's Ctrl+C (Development builds; <c>ConsoleInterrupt</c>), on the signal's thread: the same close as
    /// the close button's, through <c>WM_CLOSE</c>, guards included. False when there is no window to close yet.
    /// </summary>
    public bool CloseFromConsole()
    {
        var window = _window;
        if (window == default)
        {
            return false;
        }

        // PostMessage may be called from any thread; the request itself runs on the UI thread, as the app's own close: a
        // main window that closes to the tray still closes for Ctrl+C.
        Interlocked.Exchange(ref _consoleClose, 1);
        PInvoke.PostMessage(window, PInvoke.WM_CLOSE, default, default);
        return true;
    }

    /// <summary><c>WM_CLOSE</c>: the close button, Alt+F4, the taskbar; every close of the window is a close request.</summary>
    private void OnCloseMessage()
    {
        if (_state != State.Closing)
        {
            var reason = Interlocked.Exchange(ref _consoleClose, 0) == 1 ? CloseReason.App : CloseReason.User;
            _ = RequestCloseAsync(reason, _automated, questions: null);
        }
    }

    /// <summary>
    /// The page's guards, then the backend's, each closing, keeping or asking; an ask shows one native confirmation (or
    /// takes a test's answer), and counts as close in the automated mode. Only an approved request starts the teardown.
    /// </summary>
    private async Task<CloseReport> CloseRequestedAsync(CloseReason reason, bool automated, ICloseQuestions? questions)
    {
        string? question = null;
        var unanswered = false;
        try
        {
            var request = new CloseRequest(Name, reason, automated);
            _log.Step($"close requested ({reason}{(automated ? ", automated" : "")})");

            // The main window's others, or this window's own modals, first, each through its own guards.
            if (await CloseOthersFirstAsync(reason, automated, questions) is { } kept)
            {
                return kept;
            }

            if (_state == State.Closing)
            {
                return new CloseReport(closed: true, question, unanswered);
            }

            var page = _watch is null ? PageCloseResult.NoPage : await _watch.AskPageAsync(reason, automated, questions, TimeSpan.Zero);
            unanswered = page.Unanswered;
            if (_state == State.Closing)
            {
                return new CloseReport(closed: true, question, unanswered);
            }

            if (page.Answer.Kind == PageCloseKind.Keep)
            {
                _log.Step("close kept by the page's guard");
                return Kept();
            }

            if (PageQuestion(page.Answer) is { } asked)
            {
                question = asked;
                if (!automated && !await ConfirmAsync(asked, questions))
                {
                    _log.Step("close kept by the user (the page's question)");
                    return Kept();
                }
            }

            var verdict = _guard is null ? CloseVerdict.Close : await _guard.DecideAsync(request, _stopping.Token);
            question = verdict.Question ?? question;
            if (verdict.Kind == CloseVerdictKind.Keep)
            {
                _log.Step("close kept by the backend's guard");
                return Kept();
            }

            if (verdict.Kind == CloseVerdictKind.Ask && !await ConfirmAsync(verdict.Question!, questions))
            {
                _log.Step("close kept by the user (the backend's question)");
                return Kept();
            }

            if (page.ClosedAnyway)
            {
                _watch?.ReportClosedAnyway();
            }

            await TeardownAsync(0);
            return new CloseReport(closed: true, question, unanswered);
        }
        catch (Exception exception)
        {
            _log.Error("The close request failed", exception);
            return new CloseReport(_state == State.Closing, question, unanswered);
        }

        CloseReport Kept()
        {
            _watch?.CloseRequestKept();
            return new CloseReport(closed: false, question, unanswered);
        }
    }

    /// <summary>The question a page's answer asks: its own, or the failed guard's; null for close and keep.</summary>
    private static string? PageQuestion(PageCloseAnswer answer) => answer.Kind switch
    {
        PageCloseKind.Ask => answer.Question,
        PageCloseKind.Failed => PageCloseAnswer.FailedQuestion,
        _ => null,
    };

    /// <summary>"Close anyway" or "Keep open": the native confirmation owned by the window, or a window test's answer.</summary>
    private Task<bool> ConfirmAsync(string question, ICloseQuestions? questions) =>
        questions?.ConfirmAsync(question) ?? Task.FromResult(NativeDialog.ConfirmClose(_window, _title, question));

    /// <summary>
    /// The devtools' <c>stop</c>, for <c>spar dev</c>'s restarts (decision "M2b's decide-first questions", item 3): the
    /// session end through the same <c>WM_ENDSESSION</c> Windows sends, from a pool thread so the devtools wait on
    /// nothing; false before the window exists or once it is ending.
    /// </summary>
    public bool RequestSessionEnd()
    {
        var window = _window;
        if (window.IsNull || _sessionEnding || _destroyed)
        {
            return false;
        }

        // ENDSESSION_LOGOFF, as a sign-out sends it; SendMessage returns once the session end is done (4 s at most).
        var logoff = new LPARAM(unchecked((nint)0x80000000));
        _ = Task.Run(() => PInvoke.SendMessage(window, PInvoke.WM_ENDSESSION, new WPARAM(1), logoff));
        return true;
    }

    /// <summary>
    /// Windows ends the session (<c>WM_ENDSESSION</c> with <c>TRUE</c>), which it sends to each of the app's windows.
    /// The session end runs once for all of them, through the main window, which asks every other window's guards with
    /// its own and closes them before itself (<see cref="SessionEndAsync"/>). The first message on the UI thread holds,
    /// pumping, until every session end on the thread is done or 4 s from its start (<see cref="SessionEndHold"/>); a
    /// message that comes while one is held, or once the app's session end runs, returns at once, so no window's hold
    /// nests inside another's (decision "M3d's decide-first questions", item 4). A test process's windows share one UI
    /// thread, so a second test's session end joins the first one's hold rather than nesting in it.
    /// </summary>
    private void EndSession()
    {
        var start = Stopwatch.GetTimestamp();
        var target = Family?.Main ?? this;
        if (target._sessionEnding)
        {
            _log.Step("session ending: already under way for the app's windows");
            return;
        }

        target.StartSessionEnd(start);
        var ui = _ui!;
        if (ui.SessionEnd is { } held)
        {
            held.Add(target);
            target._log.Step("session ending: it joins the session end already held on this UI thread");
            return;
        }

        var hold = new SessionEndHold(start);
        hold.Add(target);
        ui.SessionEnd = hold;
        try
        {
            hold.Run();
        }
        finally
        {
            ui.SessionEnd = null;
        }
    }

    /// <summary>The session end reaches this window, the main one or one alone: its close starts now.</summary>
    private void StartSessionEnd(long start)
    {
        _sessionEnding = true;
        _log.Step("session ending");

        // Windows ends the browser's processes too: nothing is recovered from here on.
        _view?.EndRecovery();
        if (_state != State.Closing)
        {
            _closeRequest = SessionEndAsync(start, _automated);
        }
    }

    /// <summary>
    /// The hold is over for this window: the outcome logged, the log's queued lines written within what is left of the
    /// budget (Windows may end the process once the message returns), and a torn-down window destroyed only after it.
    /// </summary>
    private void SessionEndHeld(double held, bool finished)
    {
        var closed = _destroyed || _tornDown;
        var outcome = !closed ? "the window did not close in time" : finished ? "window closed, last work done" : "window closed, last work still running";
        _log.Step($"session end: {outcome}; WM_ENDSESSION held {held:0} ms");
        if (SparTestSession.IsSupported)
        {
            _source?.OnPhase?.Invoke($"session end held {held:0} ms");
        }

        _owner.SessionEndLogged(TimeSpan.FromMilliseconds(SessionEndMilliseconds - held));
        if (_tornDown && !_destroyed)
        {
            // Destroyed only after the message returns, should the process outlive the session end.
            PInvoke.PostMessage(_window, DestroyAfterSessionEnd, default, default);
        }
    }

    /// <summary>
    /// The session-end close: every window that closes before this one hears it at the same time, each through its own
    /// guards, then the teardown, which takes them first, cut short at 4 s from <paramref name="start"/>.
    /// </summary>
    private async Task<CloseReport> SessionEndAsync(long start, bool automated)
    {
        // The app hears it once, before any guard is asked, with what is left of the 4 s (decision "M3f's decide-first
        // questions", item 6).
        var left = TimeSpan.FromMilliseconds(SessionEndMilliseconds) - Stopwatch.GetElapsedTime(start);
        _running?.Services.GetService<Machine.SystemEventHub>()?.SessionEnding(left > TimeSpan.Zero ? left : TimeSpan.Zero);

        var others = Family?.AskAtSessionEndAsync(this, start) ?? Task.CompletedTask;
        var question = await AskGuardsAtSessionEndAsync(start, automated);
        await others;
        await TeardownAsync(0, start + Stopwatch.Frequency * SessionEndMilliseconds / 1_000);
        return new CloseReport(closed: true, question, false);
    }

    /// <summary>
    /// The window's guards at session end: the page's with <c>sessionEnd</c> (at most 2 s), the backend's in what is left
    /// of 3 s, neither able to keep the window or ask. Returns the question either would have asked.
    /// </summary>
    private async Task<string?> AskGuardsAtSessionEndAsync(long start, bool automated)
    {
        string? question = null;
        _view?.EndRecovery();
        try
        {
            var request = new CloseRequest(Name, CloseReason.SessionEnd, automated);
            var page = _watch is null
                ? PageCloseResult.NoPage
                : await _watch.AskPageAsync(CloseReason.SessionEnd, automated, questions: null, Remaining(start, SessionEndPageMilliseconds));
            question = PageQuestion(page.Answer);
            _log.Step($"session end: the page's guard answered {page.Answer.Kind}");

            var verdict = _guard is null
                ? CloseVerdict.Close
                : await _guard.DecideAsync(request, _stopping.Token, Remaining(start, SessionEndGuardsMilliseconds));
            question = verdict.Question ?? question;
            _log.Step($"session end: the backend's guard answered {verdict.Kind}");
        }
        catch (Exception exception)
        {
            _log.Error("The session-end close failed", exception);
        }

        return question;
    }

    /// <summary>What is left of <paramref name="milliseconds"/> from <paramref name="start"/>, never negative.</summary>
    private static TimeSpan Remaining(long start, int milliseconds)
    {
        var left = TimeSpan.FromMilliseconds(milliseconds) - Stopwatch.GetElapsedTime(start);
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    /// <summary>A wait of <paramref name="milliseconds"/>, cut to what is left before <paramref name="deadline"/> when there is one.</summary>
    private static TimeSpan Bounded(int milliseconds, long? deadline)
    {
        var wait = TimeSpan.FromMilliseconds(milliseconds);
        if (deadline is not { } end)
        {
            return wait;
        }

        var left = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), end);
        return left <= TimeSpan.Zero ? TimeSpan.Zero : left < wait ? left : wait;
    }

    /// <summary>
    /// The session end held on one UI thread: the windows whose session end it waits for (each the main window of its
    /// app, or a window alone), each closed and its owner's last work done (an app disposes its services), until 4 s
    /// from the first message's start. A session end that starts while it pumps joins it.
    /// </summary>
    internal sealed class SessionEndHold(long start)
    {
        private readonly List<AppWindow> _windows = [];
        private readonly Dictionary<AppWindow, Task?> _lastWork = [];

        public void Add(AppWindow window) => _windows.Add(window);

        /// <summary>Pumps until every window's session end is done, or the budget ends; then each window's last steps.</summary>
        public void Run()
        {
            var limit = start + Stopwatch.Frequency * SessionEndMilliseconds / 1_000;
            var quit = MessagePump.Until(Done, limit);
            var held = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            foreach (var window in _windows)
            {
                var finished = _lastWork.TryGetValue(window, out var work) && work is not { IsCompleted: false };
                window.SessionEndHeld(held, finished);
            }

            if (quit is { } code)
            {
                // The loop below this one ends when it sees the quit message the pump took.
                PInvoke.PostQuitMessage(code);
            }
        }

        /// <summary>Whether every window is closed and its owner's last work, started once it closed, is done.</summary>
        private bool Done()
        {
            var done = true;
            for (var index = 0; index < _windows.Count; index++)
            {
                var window = _windows[index];
                if (!(window._destroyed || window._tornDown))
                {
                    done = false;
                    continue;
                }

                if (!_lastWork.TryGetValue(window, out var work))
                {
                    work = window._owner.SessionEnded();
                    _lastWork[window] = work;
                }

                done &= work is not { IsCompleted: false };
            }

            return done;
        }
    }
}
