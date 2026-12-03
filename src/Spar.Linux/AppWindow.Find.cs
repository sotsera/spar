using Spar.AppWindows;

namespace Spar.Linux;

/// <summary>
/// The window's find in page as <see cref="IFindInPage"/>, from any thread: each request runs on the loop through the
/// view (<see cref="BrowserView"/>), and the engine's answer is awaited off it, at most <see cref="AnswerWait"/>. A window
/// that is gone or closing answers no matches.
/// </summary>
internal sealed partial class AppWindow : IFindInPage
{
    private static TimeSpan AnswerWait => TimeSpan.FromSeconds(2);

    Task<FindMatches> IFindInPage.StartAsync(string text, bool matchCase) =>
        OnLoopAsync("find", view => view.FindStart(text, matchCase));

    Task<FindMatches> IFindInPage.NextAsync() => OnLoopAsync("find next", view => view.FindMove(forward: true));

    Task<FindMatches> IFindInPage.PreviousAsync() => OnLoopAsync("find previous", view => view.FindMove(forward: false));

    Task IFindInPage.StopAsync() => OnLoopAsync("find stop", view =>
    {
        view.FindStop();
        return Task.FromResult(FindMatches.None);
    });

    /// <summary>Asks the view on the loop, then waits for its answer here; no matches without a view or an answer.</summary>
    private async Task<FindMatches> OnLoopAsync(string what, Func<BrowserView, Task<FindMatches>> request)
    {
        if (_ui is not { } ui)
        {
            return FindMatches.None;
        }

        var asked = new TaskCompletionSource<Task<FindMatches>>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(() => asked.TrySetResult(Controllable && _view is { } view ? request(view) : Task.FromResult(FindMatches.None)), what);
        try
        {
            var answer = await asked.Task.WaitAsync(AnswerWait);
            return await answer.WaitAsync(AnswerWait);
        }
        catch (TimeoutException)
        {
            _log.Warn($"The {what} request had no answer from WebKit within {AnswerWait.TotalSeconds:0} s.");
            return FindMatches.None;
        }
    }
}
