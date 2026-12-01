using System.Globalization;
using System.Runtime.InteropServices;
using Spar.Windows.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace Spar.Windows.Printing;

/// <summary>What the user chose in the print dialog: the printer and how to print on it.</summary>
/// <param name="PageRanges">WebView2's page ranges, such as <c>1-3,5</c>; empty for every page.</param>
/// <param name="Duplex">A <c>COREWEBVIEW2_PRINT_DUPLEX</c> value; 0 for the printer's default.</param>
internal sealed record PrintChoice(string Printer, int Copies, bool Collate, bool Landscape, int Duplex, string PageRanges);

/// <summary>
/// The system's print dialog (decision "M3f: the system-services spike's proposals", item 8): <c>ShowPrintUI</c> tells
/// the host nothing, so Spar shows <c>PrintDlgEx</c> itself, on an STA thread of its own and owned by the window, which
/// it disables meanwhile; the window's own thread goes on. Its choice then goes to WebView2's <c>Print</c>. With no
/// printer at all the dialog is not shown: it would open empty under Windows' "install a printer?" box, which nothing
/// but Yes or No closes, so the answer is <c>NoPrinter</c> at once.
/// </summary>
internal static class WindowsPrintDialog
{
    /// <summary>The dialog's answer: the choice, <c>Dismissed</c>, <c>NoPrinter</c>, or <c>Failed</c> with the HRESULT.</summary>
    public static Task<Result<PrintChoice, PrintError>> ShowAsync(HWND owner)
    {
        var answer = new TaskCompletionSource<Result<PrintChoice, PrintError>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                answer.TrySetResult(Show(owner));
            }
            catch (Exception exception)
            {
                answer.TrySetException(exception);
            }
        })
        {
            Name = "Spar print dialog",
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return answer.Task;
    }

    /// <summary>Page ranges as WebView2 takes them: <c>1-3,5</c>, a single page without a dash.</summary>
    internal static string Ranges(ReadOnlySpan<PrintDialog.PageRange> ranges)
    {
        var parts = new List<string>(ranges.Length);
        foreach (var range in ranges)
        {
            parts.Add(range.From == range.To
                ? range.From.ToString(CultureInfo.InvariantCulture)
                : string.Create(CultureInfo.InvariantCulture, $"{range.From}-{range.To}"));
        }

        return string.Join(',', parts);
    }

    /// <summary><c>dmDuplex</c> as WebView2's duplex: simplex, vertical (long edge), horizontal (short edge).</summary>
    internal static int DuplexOf(short duplex) => duplex switch
    {
        1 => PrintValues.OneSided,
        2 => PrintValues.TwoSidedLongEdge,
        3 => PrintValues.TwoSidedShortEdge,
        _ => 0,
    };

    private static unsafe Result<PrintChoice, PrintError> Show(HWND owner)
    {
        if (!PrintDialog.HasPrinter())
        {
            return new PrintError.NoPrinter();
        }

        var ranges = stackalloc PrintDialog.PageRange[PrintDialog.MaxRanges];
        var dialog = new PrintDialog.Dialog
        {
            StructSize = (uint)sizeof(PrintDialog.Dialog),
            Owner = owner,
            Flags = PrintDialog.NoSelection | PrintDialog.NoCurrentPage | PrintDialog.DevModeCopiesAndCollate,
            MaxPageRanges = PrintDialog.MaxRanges,
            PageRanges = ranges,
            MinPage = 1,
            MaxPage = 9999,
            StartPage = PrintDialog.GeneralPage,
        };

        var result = PrintDialog.PrintDlgEx(&dialog);
        try
        {
            if (result < 0)
            {
                var detail = PrintDialog.CommDlgExtendedError();
                return detail is PrintDialog.NoDevices or PrintDialog.NoDefaultPrinter
                    ? new PrintError.NoPrinter()
                    : new PrintError.Failed($"the print dialog failed (0x{result:X8}, 0x{detail:X})");
            }

            if (dialog.ResultAction != PrintDialog.ResultPrint)
            {
                return new PrintError.Dismissed();
            }

            if (PrinterName(dialog.DevNames) is not { Length: > 0 } printer)
            {
                return new PrintError.NoPrinter();
            }

            var chosenRanges = (dialog.Flags & PrintDialog.PageNumbers) != 0
                ? Ranges(new ReadOnlySpan<PrintDialog.PageRange>(ranges, (int)dialog.PageRangeCount))
                : "";
            return Mode(dialog.DevMode, printer, chosenRanges);
        }
        finally
        {
            Free(dialog.DevNames);
            Free(dialog.DevMode);
        }
    }

    /// <summary>The device name of <c>DEVNAMES</c>: its <c>wDeviceOffset</c>, in characters, at its second word.</summary>
    private static unsafe string? PrinterName(nint devNames)
    {
        if (devNames == 0)
        {
            return null;
        }

        var names = (ushort*)PInvoke.GlobalLock((HGLOBAL)devNames);
        try
        {
            return names is null ? null : new string((char*)names + names[1]);
        }
        finally
        {
            PInvoke.GlobalUnlock((HGLOBAL)devNames);
        }
    }

    private static unsafe PrintChoice Mode(nint devMode, string printer, string ranges)
    {
        if (devMode == 0)
        {
            return new PrintChoice(printer, 1, Collate: false, Landscape: false, 0, ranges);
        }

        var mode = (byte*)PInvoke.GlobalLock((HGLOBAL)devMode);
        try
        {
            if (mode is null)
            {
                return new PrintChoice(printer, 1, Collate: false, Landscape: false, 0, ranges);
            }

            var copies = Math.Max((short)1, *(short*)(mode + PrintDialog.CopiesOffset));
            var landscape = *(short*)(mode + PrintDialog.OrientationOffset) == 2;
            var duplex = DuplexOf(*(short*)(mode + PrintDialog.DuplexOffset));
            var collate = *(short*)(mode + PrintDialog.CollateOffset) == 1;
            return new PrintChoice(printer, copies, collate, landscape, duplex, ranges);
        }
        finally
        {
            PInvoke.GlobalUnlock((HGLOBAL)devMode);
        }
    }

    private static void Free(nint memory)
    {
        if (memory != 0)
        {
            PInvoke.GlobalFree((HGLOBAL)memory);
        }
    }
}
