using System.Runtime.InteropServices;
using Spar.AppWindows;
using Spar.Linux.Interop;

namespace Spar.Linux;

/// <summary>
/// Find in page (<c>docs/app-model.md</c> 6.8) on the view's <c>WebKitFindController</c>, which counted and found the
/// right matches within 1–21 ms in the windows spike. Each request is answered by one signal on the loop,
/// <c>found-text</c> or <c>failed-to-find-text</c>, which does not say which request it answers, so one request is with
/// WebKit at a time and the next waits for its answer. WebKit gives no active match's index,
/// so the host keeps it: 1 after a search with matches, then one more or one less per move, wrapping as the search does.
/// Loop thread.
/// </summary>
internal sealed partial class BrowserView
{
    /// <summary><c>WEBKIT_FIND_OPTIONS_CASE_INSENSITIVE</c>.</summary>
    private const uint FindCaseInsensitive = 1;

    /// <summary><c>WEBKIT_FIND_OPTIONS_WRAP_AROUND</c>.</summary>
    private const uint FindWrapAround = 16;

    /// <summary>The most matches a search counts and highlights.</summary>
    private const uint FindMaxMatches = 1_000;

    /// <summary>The requests not sent yet: one is with WebKit at a time, since its answers do not say which request they answer.</summary>
    private readonly Queue<FindPending> _findWaiting = new();
    private FindPending? _findSent;
    private nint _finder;
    private FindMatches _findMatches;

    private enum FindRequest
    {
        Start,
        Next,
        Previous,
    }

    /// <summary>
    /// Highlights every match of <paramref name="text"/> and selects the first; answered by the engine's signal. A new
    /// search replaces the requests not sent yet, which would act on the search it ends: they get no matches.
    /// </summary>
    public Task<FindMatches> FindStart(string text, bool matchCase)
    {
        if (Finder() == 0)
        {
            return Task.FromResult(FindMatches.None);
        }

        while (_findWaiting.TryDequeue(out var replaced))
        {
            replaced.Answer.TrySetResult(FindMatches.None);
        }

        var options = FindWrapAround | (matchCase ? 0 : FindCaseInsensitive);
        return Enqueue(new FindPending(FindRequest.Start, text, options));
    }

    /// <summary>Selects the next or the previous match, wrapping; with no matches, answers at once.</summary>
    public Task<FindMatches> FindMove(bool forward)
    {
        if (_finder == 0 || _view == 0)
        {
            return Task.FromResult(_findMatches);
        }

        return Enqueue(new FindPending(forward ? FindRequest.Next : FindRequest.Previous, null, 0));
    }

    /// <summary>Ends the search and clears its highlights; every request not answered yet gets no matches.</summary>
    public void FindStop()
    {
        if (_finder != 0 && _view != 0)
        {
            WebKit.webkit_find_controller_search_finish(_finder);
        }

        _findMatches = FindMatches.None;
        _findSent?.Answer.TrySetResult(FindMatches.None);
        _findSent = null;
        while (_findWaiting.TryDequeue(out var waiting))
        {
            waiting.Answer.TrySetResult(FindMatches.None);
        }
    }

    /// <summary>The view's find controller, its two answers connected on first use; 0 once the view is gone.</summary>
    private unsafe nint Finder()
    {
        if (_finder != 0 || _view == 0)
        {
            return _view == 0 ? 0 : _finder;
        }

        var finder = WebKit.webkit_web_view_get_find_controller(_view);
        var self = GCHandle.ToIntPtr(_self);
        _ = GLib.g_signal_connect_data(finder, "found-text", (delegate* unmanaged<nint, uint, nint, void>)&OnFoundText, self, 0, 0);
        _ = GLib.g_signal_connect_data(finder, "failed-to-find-text", (delegate* unmanaged<nint, nint, void>)&OnFailedToFind, self, 0, 0);
        _finder = finder;
        return finder;
    }

    private Task<FindMatches> Enqueue(FindPending pending)
    {
        _findWaiting.Enqueue(pending);
        SendNext();
        return pending.Answer.Task;
    }

    /// <summary>Sends the oldest waiting request once WebKit has answered the last; a move with no matches answers at once.</summary>
    private void SendNext()
    {
        while (_findSent is null && _view != 0 && _findWaiting.TryDequeue(out var next))
        {
            if (next.Request != FindRequest.Start && _findMatches.Count == 0)
            {
                next.Answer.TrySetResult(_findMatches);
                continue;
            }

            _findSent = next;
            switch (next.Request)
            {
                case FindRequest.Start:
                    WebKit.webkit_find_controller_search(_finder, next.Text!, next.Options, FindMaxMatches);
                    break;
                case FindRequest.Next:
                    WebKit.webkit_find_controller_search_next(_finder);
                    break;
                default:
                    WebKit.webkit_find_controller_search_previous(_finder);
                    break;
            }
        }
    }

    /// <summary>WebKit answered the request it has: <paramref name="count"/> matches, or none for a failed one.</summary>
    private void Answered(uint? count)
    {
        if (_findSent is not { } sent)
        {
            return;
        }

        _findSent = null;
        if (sent.Request != FindRequest.Start && count is null)
        {
            _log.Warn($"WebKit failed to find the {sent.Request.ToString().ToLowerInvariant()} match of a search with {_findMatches.Count}; the active match is kept.");
        }

        _findMatches = (sent.Request, count) switch
        {
            (FindRequest.Start, null or 0) => FindMatches.None,
            (FindRequest.Start, { } found) => new FindMatches((int)Math.Min(found, FindMaxMatches), 1),
            (_, null) => _findMatches,
            (FindRequest.Next, _) => _findMatches with { Index = (_findMatches.Index % _findMatches.Count) + 1 },
            _ => _findMatches with { Index = _findMatches.Index <= 1 ? _findMatches.Count : _findMatches.Index - 1 },
        };
        sent.Answer.TrySetResult(_findMatches);
        SendNext();
    }

    [UnmanagedCallersOnly]
    private static void OnFoundText(nint finder, uint count, nint data)
    {
        if (GCHandle.FromIntPtr(data).Target is BrowserView browser && browser._view != 0)
        {
            browser.Answered(count);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnFailedToFind(nint finder, nint data)
    {
        if (GCHandle.FromIntPtr(data).Target is BrowserView browser && browser._view != 0)
        {
            browser.Answered(null);
        }
    }

    /// <summary>A find request on its way to WebKit, with the search's text and options, and its answer.</summary>
    private sealed record FindPending(FindRequest Request, string? Text, uint Options)
    {
        public TaskCompletionSource<FindMatches> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
