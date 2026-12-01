using System.Runtime.InteropServices;

namespace Spar.Windows.Interop;

/// <summary>
/// The system's print dialog, <c>PrintDlgEx</c> (commdlg.h), hand-declared: <c>PRINTDLGEX</c>'s packing differs by
/// architecture, so CsWin32 will not generate it for an AnyCPU project. The layout is the 64-bit one (x64 and arm64, the
/// only Windows targets Spar publishes): 136 bytes, which a test checks. <c>DEVMODEW</c> is read at its fixed offsets.
/// </summary>
internal static unsafe partial class PrintDialog
{
    /// <summary><c>PD_PAGENUMS</c>: the user chose page ranges; <c>PD_NOSELECTION</c>, <c>PD_NOCURRENTPAGE</c>.</summary>
    public const uint PageNumbers = 0x2;
    public const uint NoSelection = 0x4;
    public const uint NoCurrentPage = 0x800000;

    /// <summary><c>PD_USEDEVMODECOPIESANDCOLLATE</c>: copies and collation are read from the <c>DEVMODE</c>.</summary>
    public const uint DevModeCopiesAndCollate = 0x40000;

    /// <summary><c>START_PAGE_GENERAL</c>: the dialog opens on its General page.</summary>
    public const uint GeneralPage = 0xFFFFFFFF;

    /// <summary><c>PD_RESULT_PRINT</c>; <c>PD_RESULT_CANCEL</c> is 0 and <c>PD_RESULT_APPLY</c> 2.</summary>
    public const uint ResultPrint = 1;

    /// <summary><c>PDERR_NODEVICES</c> and <c>PDERR_NODEFAULTPRN</c> from <c>CommDlgExtendedError</c>: no printer.</summary>
    public const uint NoDevices = 0x1007;
    public const uint NoDefaultPrinter = 0x1008;

    /// <summary>The most page ranges the dialog takes.</summary>
    public const int MaxRanges = 32;

    /// <summary><c>DEVMODEW</c>'s offsets of <c>dmOrientation</c>, <c>dmCopies</c>, <c>dmDuplex</c> and <c>dmCollate</c>.</summary>
    public const int OrientationOffset = 76;
    public const int CopiesOffset = 86;
    public const int DuplexOffset = 94;
    public const int CollateOffset = 100;

    /// <summary><c>PRINTER_ENUM_LOCAL</c> and <c>PRINTER_ENUM_CONNECTIONS</c>: the printers the print dialog lists.</summary>
    public const uint LocalAndConnections = 0x2 | 0x4;

    /// <summary>
    /// Whether the user has a printer. Without one the print dialog opens empty with Windows' own "install a printer?"
    /// box over it, which has no cancel button (Windows Sandbox, M3f step 5), so Spar answers <c>noPrinter</c> instead.
    /// </summary>
    public static bool HasPrinter()
    {
        _ = EnumPrinters(LocalAndConnections, 0, 4, 0, 0, out var needed, out var returned);
        return needed > 0 || returned > 0;
    }

    [LibraryImport("winspool.drv", EntryPoint = "EnumPrintersW")]
    private static partial int EnumPrinters(uint flags, nint name, uint level, nint buffer, uint size, out uint needed, out uint returned);

    [LibraryImport("comdlg32", EntryPoint = "PrintDlgExW")]
    public static partial int PrintDlgEx(Dialog* dialog);

    [LibraryImport("comdlg32")]
    public static partial uint CommDlgExtendedError();

    /// <summary><c>PRINTDLGEXW</c>, 64-bit layout.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Dialog
    {
        public uint StructSize;
        public nint Owner;
        public nint DevMode;
        public nint DevNames;
        public nint DeviceContext;
        public uint Flags;
        public uint Flags2;
        public uint ExclusionFlags;
        public uint PageRangeCount;
        public uint MaxPageRanges;
        public PageRange* PageRanges;
        public uint MinPage;
        public uint MaxPage;
        public uint Copies;
        public nint Instance;
        public nint PrintTemplateName;
        public nint Callback;
        public uint PropertyPageCount;
        public nint PropertyPages;
        public uint StartPage;
        public uint ResultAction;
    }

    /// <summary><c>PRINTPAGERANGE</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PageRange
    {
        public uint From;
        public uint To;
    }
}
