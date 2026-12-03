using Spar.AppWindows;

namespace Spar.Windows;

/// <summary>
/// The window's find in page as <see cref="IFindInPage"/>, from any thread: each request runs on the UI thread through
/// the view (<see cref="BrowserView"/>), and a window that is gone or closing answers no matches.
/// </summary>
internal sealed partial class AppWindow : IFindInPage
{
    Task<FindMatches> IFindInPage.StartAsync(string text, bool matchCase) =>
        OnUiAsync("find", view => view.FindStartAsync(text, matchCase));

    Task<FindMatches> IFindInPage.NextAsync() => OnUiAsync("find next", view => view.FindMoveAsync(forward: true));

    Task<FindMatches> IFindInPage.PreviousAsync() => OnUiAsync("find previous", view => view.FindMoveAsync(forward: false));

    Task IFindInPage.StopAsync() => OnUiAsync("find stop", view =>
    {
        view.FindStop();
        return Task.FromResult(FindMatches.None);
    });

    /// <summary>Runs <paramref name="work"/> on the UI thread with the window's view; no matches without one.</summary>
    private Task<FindMatches> OnUiAsync(string what, Func<BrowserView, Task<FindMatches>> work)
    {
        if (_ui is not { } ui)
        {
            return Task.FromResult(FindMatches.None);
        }

        var done = new TaskCompletionSource<FindMatches>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(
            async () =>
            {
                try
                {
                    done.TrySetResult(Controllable && _view is { } view ? await work(view) : FindMatches.None);
                }
                catch (Exception exception)
                {
                    done.TrySetException(exception);
                }
            },
            what);
        return done.Task;
    }
}
