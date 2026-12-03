using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Spar.Windows.Interop;

// Printing, hand-declared from WebView2.h (see WebView2.Environment.cs for the rules): the print settings an environment
// creates (ICoreWebView2Environment6.CreatePrintSettings), filled from Spar's own print dialog or a PDF's options, and the
// completions of ICoreWebView2_16.Print and ICoreWebView2_7.PrintToPdf.

/// <summary><c>ICoreWebView2PrintSettings2</c>, flat: PrintSettings 3–28, _2 29–44.</summary>
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16, Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("CA7F0E1F-3484-41D1-8C1A-65CD44A63F8D")]
internal partial interface ICoreWebView2PrintSettings2
{
    // ICoreWebView2PrintSettings
    [PreserveSig] int Slot003_GetOrientation();
    void PutOrientation(int orientation);
    [PreserveSig] int Slot005_GetScaleFactor();
    [PreserveSig] int Slot006_PutScaleFactor();
    [PreserveSig] int Slot007_GetPageWidth();
    void PutPageWidth(double pageWidth);
    [PreserveSig] int Slot009_GetPageHeight();
    void PutPageHeight(double pageHeight);
    [PreserveSig] int Slot011_GetMarginTop();
    void PutMarginTop(double marginTop);
    [PreserveSig] int Slot013_GetMarginBottom();
    void PutMarginBottom(double marginBottom);
    [PreserveSig] int Slot015_GetMarginLeft();
    void PutMarginLeft(double marginLeft);
    [PreserveSig] int Slot017_GetMarginRight();
    void PutMarginRight(double marginRight);
    [PreserveSig] int Slot019_GetShouldPrintBackgrounds();
    void PutShouldPrintBackgrounds(int shouldPrintBackgrounds);
    [PreserveSig] int Slot021_GetShouldPrintSelectionOnly();
    [PreserveSig] int Slot022_PutShouldPrintSelectionOnly();
    [PreserveSig] int Slot023_GetShouldPrintHeaderAndFooter();
    void PutShouldPrintHeaderAndFooter(int shouldPrintHeaderAndFooter);
    [PreserveSig] int Slot025_GetHeaderTitle();
    [PreserveSig] int Slot026_PutHeaderTitle();
    [PreserveSig] int Slot027_GetFooterUri();
    [PreserveSig] int Slot028_PutFooterUri();
    // ICoreWebView2PrintSettings2
    [PreserveSig] int Slot029_GetPageRanges();
    void PutPageRanges(string value);
    [PreserveSig] int Slot031_GetPagesPerSide();
    [PreserveSig] int Slot032_PutPagesPerSide();
    [PreserveSig] int Slot033_GetCopies();
    void PutCopies(int value);
    [PreserveSig] int Slot035_GetCollation();
    void PutCollation(int value);
    [PreserveSig] int Slot037_GetColorMode();
    [PreserveSig] int Slot038_PutColorMode();
    [PreserveSig] int Slot039_GetDuplex();
    void PutDuplex(int value);
    [PreserveSig] int Slot041_GetMediaSize();
    [PreserveSig] int Slot042_PutMediaSize();
    [PreserveSig] int Slot043_GetPrinterName();
    void PutPrinterName(string value);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("8fd80075-ed08-42db-8570-f5d14977461e")]
internal partial interface ICoreWebView2PrintCompletedHandler
{
    void Invoke(int errorCode, int result);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("ccf1ef04-fd8e-4d5f-b2de-0983e41b8c36")]
internal partial interface ICoreWebView2PrintToPdfCompletedHandler
{
    void Invoke(int errorCode, int result);
}

/// <summary>
/// Completes with <c>Print</c>'s or <c>PrintToPdf</c>'s outcome: the HRESULT and the status (<c>COREWEBVIEW2_PRINT_STATUS</c>)
/// or, for a PDF, whether it was written (1).
/// </summary>
[GeneratedComClass]
internal sealed partial class PrintCompleted : ICoreWebView2PrintCompletedHandler, ICoreWebView2PrintToPdfCompletedHandler
{
    private readonly TaskCompletionSource<(int ErrorCode, int Result)> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<(int ErrorCode, int Result)> Task => _completion.Task;

    public void Invoke(int errorCode, int result) => _completion.TrySetResult((errorCode, result));
}

/// <summary>The print settings' and outcomes' values Spar uses.</summary>
internal static class PrintValues
{
    /// <summary><c>COREWEBVIEW2_PRINT_ORIENTATION_LANDSCAPE</c>; portrait is 0.</summary>
    public const int Landscape = 1;

    /// <summary><c>COREWEBVIEW2_PRINT_COLLATION_COLLATED</c> and <c>_UNCOLLATED</c>.</summary>
    public const int Collated = 1;
    public const int Uncollated = 2;

    /// <summary><c>COREWEBVIEW2_PRINT_DUPLEX_ONE_SIDED</c>, <c>_TWO_SIDED_LONG_EDGE</c>, <c>_TWO_SIDED_SHORT_EDGE</c>.</summary>
    public const int OneSided = 1;
    public const int TwoSidedLongEdge = 2;
    public const int TwoSidedShortEdge = 3;

    /// <summary><c>COREWEBVIEW2_PRINT_STATUS_SUCCEEDED</c>, <c>_PRINTER_UNAVAILABLE</c>; any other is <c>_OTHER_ERROR</c>.</summary>
    public const int Succeeded = 0;
    public const int PrinterUnavailable = 1;
}
