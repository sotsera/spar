using Spar.Printing;
using Spar.Windows.Printing;

namespace Spar.Windows;

/// <summary>
/// The window's printing as <see cref="INativePrinter"/>, from any thread: the print dialog on a thread of its own,
/// owned by the window, then the print and the PDF on the UI thread through the view. A window that is gone or closing
/// answers <c>unavailable</c>.
/// </summary>
internal sealed partial class AppWindow : INativePrinter
{
    async Task<Result<PrintError>> INativePrinter.PrintAsync(CancellationToken cancellationToken)
    {
        if (!Controllable || _view is null)
        {
            return new PrintError.Unavailable("the window is not open");
        }

        var chosen = await WindowsPrintDialog.ShowAsync(_window);
        if (!chosen.TryGetValue(out var choice))
        {
            return chosen.Error;
        }

        return await OnUiAsync("print", view => view.PrintAsync(choice));
    }

    Task<Result<PrintError>> INativePrinter.PrintToPdfAsync(PdfOptions options, string path, CancellationToken cancellationToken) =>
        OnUiAsync("print to PDF", view => view.PrintToPdfAsync(options, path));

    /// <summary>Runs <paramref name="work"/> on the UI thread with the window's view; <c>unavailable</c> without one.</summary>
    private Task<Result<PrintError>> OnUiAsync(string what, Func<BrowserView, Task<Result<PrintError>>> work)
    {
        if (_ui is not { } ui)
        {
            return Task.FromResult<Result<PrintError>>(new PrintError.Unavailable("the window is not open"));
        }

        var done = new TaskCompletionSource<Result<PrintError>>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(
            async () =>
            {
                try
                {
                    done.TrySetResult(Controllable && _view is { } view
                        ? await work(view)
                        : new PrintError.Unavailable("the window is not open"));
                }
                catch (Exception exception)
                {
                    done.TrySetResult(new PrintError.Failed(exception.Message));
                }
            },
            what);
        return done.Task;
    }
}
