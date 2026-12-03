using System.Runtime.InteropServices;
using Spar.Windows.Interop;
using Spar.Windows.Printing;

namespace Spar.Windows;

/// <summary>
/// The view's printing (UI thread): the page printed with the print dialog's choice (<c>ICoreWebView2_16.Print</c>), and
/// the page as a PDF (<c>ICoreWebView2_7.PrintToPdf</c>), both with print settings the environment creates. Each
/// completes later, on the UI thread, and never waits on it.
/// </summary>
internal sealed partial class BrowserView
{
    /// <summary>A4 and Letter in inches, WebView2's unit.</summary>
    private const double A4Width = 8.27;
    private const double A4Height = 11.69;
    private const double LetterWidth = 8.5;
    private const double LetterHeight = 11;

    /// <summary>Prints the page on the chosen printer (UI thread); <c>unavailable</c> when the printer is not.</summary>
    public async Task<Result<PrintError>> PrintAsync(PrintChoice choice)
    {
        if (_environment is not { } environment || _webView is not { } webView)
        {
            return new PrintError.Unavailable("the window's page is not loaded");
        }

        var raw = environment.CreatePrintSettings();
        var settings = Com.Borrow<ICoreWebView2PrintSettings2>(raw);
        try
        {
            settings.PutPrinterName(choice.Printer);
            settings.PutCopies(choice.Copies);
            settings.PutOrientation(choice.Landscape ? PrintValues.Landscape : 0);
            settings.PutCollation(choice.Collate ? PrintValues.Collated : PrintValues.Uncollated);
            if (choice.Duplex != 0)
            {
                settings.PutDuplex(choice.Duplex);
            }

            if (choice.PageRanges.Length > 0)
            {
                settings.PutPageRanges(choice.PageRanges);
            }

            var completed = new PrintCompleted();
            webView.Print(raw, completed);
            var (errorCode, status) = await completed.Task;
            _log.Step($"printed on '{choice.Printer}': 0x{errorCode:X8}, status {status}");
            return errorCode < 0 ? new PrintError.Failed($"the print failed (0x{errorCode:X8})")
                : status == PrintValues.Succeeded ? Result.Success
                : status == PrintValues.PrinterUnavailable ? new PrintError.Unavailable($"the printer '{choice.Printer}' is not available")
                : new PrintError.Failed("the printer reported an error");
        }
        finally
        {
            Com.Release(settings);
            Marshal.Release(raw);
        }
    }

    /// <summary>Writes the page as a PDF to <paramref name="path"/> (UI thread).</summary>
    public async Task<Result<PrintError>> PrintToPdfAsync(PdfOptions options, string path)
    {
        if (_environment is not { } environment || _webView is not { } webView)
        {
            return new PrintError.Unavailable("the window's page is not loaded");
        }

        var raw = environment.CreatePrintSettings();
        var settings = Com.Borrow<ICoreWebView2PrintSettings2>(raw);
        try
        {
            var (width, height) = options.Paper == Paper.Letter ? (LetterWidth, LetterHeight) : (A4Width, A4Height);
            settings.PutPageWidth(width);
            settings.PutPageHeight(height);
            settings.PutOrientation(options.Landscape ? PrintValues.Landscape : 0);
            settings.PutShouldPrintBackgrounds(options.Background ? 1 : 0);
            settings.PutShouldPrintHeaderAndFooter(0);
            if (options.Margins == PdfMargins.None)
            {
                settings.PutMarginTop(0);
                settings.PutMarginBottom(0);
                settings.PutMarginLeft(0);
                settings.PutMarginRight(0);
            }

            var completed = new PrintCompleted();
            webView.PrintToPdf(path, raw, completed);
            var (errorCode, written) = await completed.Task;
            _log.Step($"PDF printed: 0x{errorCode:X8}, written {written != 0}");
            return errorCode < 0 ? new PrintError.Failed($"the PDF could not be made (0x{errorCode:X8})")
                : written != 0 ? Result.Success
                : new PrintError.Failed("the engine did not write the PDF");
        }
        finally
        {
            Com.Release(settings);
            Marshal.Release(raw);
        }
    }
}
