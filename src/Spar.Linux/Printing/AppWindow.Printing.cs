using Spar.Printing;

namespace Spar.Linux;

/// <summary>
/// The window's printing as <see cref="INativePrinter"/>, from any thread: the print portal checked off the loop, then
/// the dialog, the print and the PDF started on the loop through the view, and awaited here. A window that is gone or
/// closing answers <c>unavailable</c>. The page's <c>window.print()</c> goes to the app's print service, which logs it.
/// </summary>
internal sealed partial class AppWindow : INativePrinter
{
    private const string PrintPortal = "org.freedesktop.portal.Print";

    async Task<Result<PrintError>> INativePrinter.PrintAsync(CancellationToken cancellationToken)
    {
        // Without the portal GTK's print dialog fails only once shown: say why at once.
        if (await Task.Run(() => Portals.Missing(PrintPortal, "print"), cancellationToken) is { } missing)
        {
            _log.Warn($"No print dialog: {missing}");
            return new PrintError.Unavailable(missing);
        }

        return await OnLoopAsync("print", view => view.PrintAsync(_window));
    }

    Task<Result<PrintError>> INativePrinter.PrintToPdfAsync(PdfOptions options, string path, CancellationToken cancellationToken) =>
        OnLoopAsync("print to PDF", view => view.PrintToPdfAsync(options, path));

    /// <summary>The page's <c>window.print()</c> (loop thread): the dialog and the print run on, off the page's call.</summary>
    private void OnPrintRequested() => _host?.PrintService?.FromPage(_host);

    /// <summary>Starts <paramref name="work"/> on the loop with the window's view, then awaits it here.</summary>
    private async Task<Result<PrintError>> OnLoopAsync(string what, Func<BrowserView, Task<Result<PrintError>>> work)
    {
        if (_ui is not { } ui)
        {
            return new PrintError.Unavailable("the window is not open");
        }

        var started = new TaskCompletionSource<Task<Result<PrintError>>>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(
            () =>
            {
                try
                {
                    started.TrySetResult(Controllable && _view is { } view
                        ? work(view)
                        : Task.FromResult<Result<PrintError>>(new PrintError.Unavailable("the window is not open")));
                }
                catch (Exception exception)
                {
                    started.TrySetResult(Task.FromResult<Result<PrintError>>(new PrintError.Failed(exception.Message)));
                }
            },
            what);
        return await await started.Task;
    }
}
