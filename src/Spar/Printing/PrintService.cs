using Microsoft.Extensions.Logging;
using Spar.AppWindows;
using Spar.Files;
using Spar.Runtime;

namespace Spar.Printing;

/// <summary>
/// A window's printing as its host does it (decision "M3f: the system-services spike's proposals", items 8 to 11): the
/// system's print dialog over the window, then the page printed with the choice; and the page as a PDF into a file.
/// Any thread; neither blocks the window's thread.
/// </summary>
internal interface INativePrinter
{
    /// <summary>Shows the print dialog owned by the window and prints the page as chosen; done once the job is handed over.</summary>
    Task<Result<PrintError>> PrintAsync(CancellationToken cancellationToken);

    /// <summary>Writes the page as a PDF to <paramref name="path"/>, a file of Spar's own in its cache folder.</summary>
    Task<Result<PrintError>> PrintToPdfAsync(PdfOptions options, string path, CancellationToken cancellationToken);
}

/// <summary>
/// The test host's printing (<c>app.Printing</c>): it answers every print dialog, so none shows and no printer is used,
/// and writes a stand-in PDF for a window with no engine of its own (a test without the Window surface).
/// </summary>
internal interface IPrintRecorder
{
    /// <summary>The test's answer to a print dialog of the window <paramref name="windowId"/>.</summary>
    Result<PrintError> Printed(string windowId);

    /// <summary>Writes a stand-in PDF to <paramref name="path"/> for a window that has no engine.</summary>
    Result<PrintError> WrotePdf(string windowId, PdfOptions options, string path);
}

/// <summary>
/// Spar's printing for the page's <c>print</c>, its <c>window.print()</c> and <see cref="IPrinting"/>: one dialog of a
/// window at a time, the test host's recorder in place of the dialog, and a PDF made in the cache folder and then
/// written to its target through the target's grant.
/// </summary>
internal sealed class PrintService(SparFolders folders, IPrintRecorder? recorder, ILogger<PrintService> log)
{
    /// <summary>The print dialog of <paramref name="window"/>, then the page printed; or the test's answer under the test host.</summary>
    public async Task<Result<PrintError>> ShowAsync(HostWindow? window, CancellationToken cancellationToken)
    {
        var windowId = window?.Id ?? WindowRoutes.Main;
        if (recorder is not null)
        {
            return Logged(windowId, "print", recorder.Printed(windowId));
        }

        if (window?.Printer is not { } printer)
        {
            return new PrintError.Unavailable("the window is not open, or its host cannot print");
        }

        if (!window.TryBeginDialog())
        {
            return new PrintError.Unavailable("another dialog of this window is open");
        }

        try
        {
            return Logged(windowId, "print", await printer.PrintAsync(cancellationToken));
        }
        finally
        {
            window.EndDialog();
        }
    }

    /// <summary>
    /// The page's <c>window.print()</c>, which returns at once: the dialog and the print run on, and their outcome goes
    /// only to the log.
    /// </summary>
    public void FromPage(HostWindow? window)
    {
        _ = Run();

        async Task Run()
        {
            try
            {
                _ = await ShowAsync(window, CancellationToken.None);
            }
            catch (Exception exception)
            {
                log.LogError(exception, "The page's window.print() failed.");
            }
        }
    }

    /// <summary>
    /// Makes the page of <paramref name="window"/> a PDF in the cache folder, then has <paramref name="write"/> copy it to
    /// its target (a grant's safe write); the cache's file is deleted either way.
    /// </summary>
    public async Task<Result<PrintError>> WritePdfAsync(
        HostWindow? window,
        PdfOptions options,
        Func<Func<Stream, CancellationToken, Task>, CancellationToken, Task<Result<FileAccessError>>> write,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        var windowId = window?.Id ?? WindowRoutes.Main;
        var folder = Path.Combine(folders.Cache, "print");
        var made = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".pdf");
        try
        {
            Directory.CreateDirectory(folder);
            var printed = await MakePdfAsync(window, windowId, options, made, cancellationToken);
            if (!printed.IsSuccess)
            {
                return printed;
            }

            if (!File.Exists(made))
            {
                return Logged(windowId, "PDF", new PrintError.Failed("the engine reported a PDF but wrote none"));
            }

            var written = await write(
                async (target, token) =>
                {
                    await using var source = new FileStream(made, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
                    await source.CopyToAsync(target, token);
                },
                cancellationToken);
            return Logged(windowId, "PDF", written.IsSuccess ? Result.Success : new PrintError.WriteFailed(written.Error));
        }
        catch (IOException exception)
        {
            return Logged(windowId, "PDF", new PrintError.Failed(exception.Message));
        }
        catch (UnauthorizedAccessException exception)
        {
            return Logged(windowId, "PDF", new PrintError.Failed(exception.Message));
        }
        finally
        {
            TryDelete(made);
        }
    }

    private async Task<Result<PrintError>> MakePdfAsync(HostWindow? window, string windowId, PdfOptions options, string path, CancellationToken cancellationToken)
    {
        if (window?.Printer is { } printer)
        {
            return await printer.PrintToPdfAsync(options, path, cancellationToken);
        }

        if (recorder is not null)
        {
            return recorder.WrotePdf(windowId, options, path);
        }

        return new PrintError.Unavailable("the window is not open, or its host cannot print");
    }

    private Result<PrintError> Logged(string windowId, string what, Result<PrintError> outcome)
    {
        if (outcome.IsSuccess)
        {
            log.LogInformation("Printing ({What}) in window {Window}: done.", what, windowId);
        }
        else
        {
            log.LogInformation("Printing ({What}) in window {Window}: {Outcome}.", what, windowId, Describe(outcome.Error));
        }

        return outcome;
    }

    /// <summary>A print error in a log line: <c>dismissed</c>, <c>unavailable (no print portal …)</c>.</summary>
    internal static string Describe(PrintError error) => error switch
    {
        PrintError.Dismissed => "dismissed",
        PrintError.NoPrinter => "no printer",
        PrintError.Unavailable unavailable => $"unavailable ({unavailable.Reason})",
        PrintError.Failed failed => $"failed ({failed.Reason})",
        PrintError.WriteFailed writeFailed => $"not written ({writeFailed.Error.GetType().Name})",
    };

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A file the cache keeps is removed with the cache; it holds a page the app showed anyway.
        }
    }
}

/// <summary>
/// A window's <see cref="IPrinting"/>: the window it is for, resolved at each call (a window not made yet or gone has no
/// host, and its call is <see cref="PrintError.Unavailable"/>, unless the test host answers).
/// </summary>
internal sealed class WindowPrinting(Func<HostWindow?> window, Func<PrintService?> service) : IPrinting
{
    public async Task<Result<FileGrant, PrintError>> ToPdfAsync(PdfOptions options, FolderGrant destination, string fileName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        if (service() is not { } printing)
        {
            return new PrintError.Unavailable("the app's services are not built yet");
        }

        if (!destination.ResolvePath(fileName).TryGetValue(out var target))
        {
            return new PrintError.WriteFailed(destination.ResolvePath(fileName).Error);
        }

        var written = await printing.WritePdfAsync(
            window(), options, (copy, token) => destination.WriteAsync(fileName, copy, token), cancellationToken);
        if (!written.IsSuccess)
        {
            return written.Error;
        }

        return destination.GrantFile(target) is { } grant
            ? grant
            : new PrintError.WriteFailed(new FileAccessError.Failed("the PDF was written, but the window holds the most grants it may (1,000)"));
    }
}

/// <summary>
/// The services' <see cref="IPrinting"/> (decision "M3f's decide-first questions", item 3): the calling window's in a
/// command's scope, the main window's elsewhere; with no window, the test host's recorder when there is one.
/// </summary>
internal sealed class SparPrinting(SparCall call, IWindows windows, PrintService service) : IPrinting
{
    public Task<Result<FileGrant, PrintError>> ToPdfAsync(PdfOptions options, FolderGrant destination, string fileName, CancellationToken cancellationToken) =>
        new WindowPrinting(() => call.HostWindow ?? Main()?.HostWindow, () => service).ToPdfAsync(options, destination, fileName, cancellationToken);

    private AppWindowHandle? Main()
    {
        try
        {
            return windows.Main as AppWindowHandle;
        }
        catch (InvalidOperationException)
        {
            // No window here: a test without the Window surface, or a host that opens none.
            return null;
        }
    }
}
