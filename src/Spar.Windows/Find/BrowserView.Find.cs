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
    /// Highlights every match of <paramref name="text"/> and makes the first active. <c>Start</c> completes with the
    /// count already final (M1b step 9).
    /// </summary>
    public async Task<FindMatches> FindStartAsync(string text, bool matchCase)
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

    /// <summary>
    /// Moves the active match forward or back, wrapping. The index changes with <c>ActiveMatchIndexChanged</c>, which
    /// each move raised in M1b step 9; the move waits for it, at most a second.
    /// </summary>
    public async Task<FindMatches> FindMoveAsync(bool forward)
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
