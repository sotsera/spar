using System.Runtime.InteropServices;
using Spar.AppWindows;
using Spar.Windows.Interop;

namespace Spar.Windows;

/// <summary>
/// Find in page (<c>docs/app-model.md</c> 6.8) on WebView2's find API (<c>ICoreWebView2_28::get_Find</c>), stable since
/// Runtime 139.0.3405.78, Spar's minimum. The browser's own find bar, a popup window of the browser process, is always
/// suppressed: the page draws the bar (M1b step 9, <c>docs/evidence/webview2-flags</c>). The session is the view's own,
/// made on the first search and released with the controller. UI thread.
/// </summary>
internal sealed partial class BrowserView
{
    /// <summary>How long a move waits for the engine's <c>ActiveMatchIndexChanged</c> before it reads the index anyway.</summary>
    private const int FindMoveWaitMilliseconds = 1_000;

    private ICoreWebView2Find? _find;
    private TaskCompletionSource? _findMoved;
    private bool _findStarted;

    /// <summary>
    /// The request with the engine now; the next one waits for it to be answered, as on Linux. Each keystroke in the bar
    /// starts a search, and starts and moves sent while one was still with the engine left the bar without an answer
    /// for the last search (the Notebook's journey in M3's CI runs); a move's <c>ActiveMatchIndexChanged</c> does not
    /// say which request it answers either.
    /// </summary>
    private Task _findTurn = Task.CompletedTask;

    /// <summary>The searches asked for: a request whose search was replaced before its turn is answered with no matches.</summary>
    private int _findSearch;

    /// <summary>
    /// Highlights every match of <paramref name="text"/> and makes the first active. <c>Start</c> completes with the
    /// count already final (M1b step 9).
    /// </summary>
    public Task<FindMatches> FindStartAsync(string text, bool matchCase)
    {
        var search = ++_findSearch;
        return FindTurnAsync(search, () => FindStartNowAsync(text, matchCase));
    }

    /// <summary>
    /// Moves the active match forward or back, wrapping. The index changes with <c>ActiveMatchIndexChanged</c>, which
    /// each move raised in M1b step 9; the move waits for it, at most a second.
    /// </summary>
    public Task<FindMatches> FindMoveAsync(bool forward) => FindTurnAsync(_findSearch, () => FindMoveNowAsync(forward));

    /// <summary>
    /// Runs <paramref name="request"/> once the request before it was answered (UI thread: the turn's continuation runs
    /// on the thread that ends the previous turn, which is this one). A newer search asked meanwhile answers it with no
    /// matches without sending it.
    /// </summary>
    private async Task<FindMatches> FindTurnAsync(int search, Func<Task<FindMatches>> request)
    {
        var previous = _findTurn;
        var mine = new TaskCompletionSource();
        _findTurn = mine.Task;
        try
        {
            await previous;
            return search == _findSearch ? await request() : FindMatches.None;
        }
        finally
        {
            mine.SetResult();
        }
    }

    private async Task<FindMatches> FindStartNowAsync(string text, bool matchCase)
    {
        if (FindSession() is not { } find || _environment is not ICoreWebView2Environment15 environment)
        {
            return FindMatches.None;
        }

        // Start takes the options' own pointer, which the host owns until the call returned.
        var pointer = environment.CreateFindOptions();
        var options = Com.Borrow<ICoreWebView2FindOptions>(pointer);
        try
        {
            options.PutFindTerm(text);
            options.PutIsCaseSensitive(matchCase ? 1 : 0);
            options.PutShouldHighlightAllMatches(1);
            options.PutSuppressDefaultFindDialog(1);
            var started = new FindStartCompleted();
            find.Start(pointer, started);
            _findStarted = true;
            await started.Task;
        }
        finally
        {
            Com.Release(options);
            Marshal.Release(pointer);
        }

        return MatchesOf(find);
    }

    private async Task<FindMatches> FindMoveNowAsync(bool forward)
    {
        if (_find is not { } find || !_findStarted || find.GetMatchCount() == 0)
        {
            return _find is { } current && _findStarted ? MatchesOf(current) : FindMatches.None;
        }

        var moved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _findMoved = moved;
        if (forward)
        {
            find.FindNext();
        }
        else
        {
            find.FindPrevious();
        }

        await Task.WhenAny(moved.Task, Task.Delay(FindMoveWaitMilliseconds));
        _findMoved = null;
        return MatchesOf(find);
    }

    /// <summary>Clears the highlights of the last search, if one is open.</summary>
    public void FindStop()
    {
        // Requests still waiting for their turn belong to the search this ends.
        _findSearch++;
        if (_find is { } find && _findStarted)
        {
            find.Stop();
            _findStarted = false;
        }
    }

    /// <summary>The view's find session, made on the first search; null before the controller exists.</summary>
    private ICoreWebView2Find? FindSession()
    {
        if (_find is not null || _webView is not ICoreWebView2_28 webView)
        {
            return _find;
        }

        var find = Com.Take<ICoreWebView2Find>(webView.GetFind());
        var moved = Handler(_generation, "find moved", _ => _findMoved?.TrySetResult());
        Subscribe(moved, find.AddActiveMatchIndexChanged(moved), find.RemoveActiveMatchIndexChanged);
        _find = find;
        return find;
    }

    /// <summary>
    /// The matches as the session has them now. A session released meanwhile (the controller closed during the wait)
    /// has none.
    /// </summary>
    private FindMatches MatchesOf(ICoreWebView2Find find) =>
        ReferenceEquals(_find, find) ? new FindMatches(find.GetMatchCount(), find.GetActiveMatchIndex()) : FindMatches.None;

    /// <summary>With the controller: after its events are removed, before the WebView is released.</summary>
    private void ReleaseFind()
    {
        Com.Release(_find);
        _find = null;
        _findMoved = null;
        _findStarted = false;
    }
}
