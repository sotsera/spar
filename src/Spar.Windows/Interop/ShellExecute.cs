using System.Runtime.InteropServices;

namespace Spar.Windows.Interop;

/// <summary>
/// <c>ShellExecuteExW</c> and <c>SHELLEXECUTEINFOW</c> from the Windows SDK's um/shellapi.h, declared by hand: CsWin32
/// generates them only for one CPU architecture, since 32-bit Windows packs the structure on 1 byte. Spar ships 64-bit
/// executables only (x64 and Arm64), where the structure is naturally aligned and 112 bytes long (checked by a test).
/// With them, two calls of um/shlobj_core.h for showing a file in its folder.
/// </summary>
internal static partial class ShellExecute
{
    /// <summary><c>SEE_MASK_NOASYNC</c>: the call returns once the program was started.</summary>
    public const uint MaskNoAsync = 0x100;

    /// <summary><c>SEE_MASK_FLAG_NO_UI</c>: no error message and no "open with" choice; the call fails instead.</summary>
    public const uint MaskNoUi = 0x400;

    /// <summary><c>SW_SHOWNORMAL</c>.</summary>
    public const int ShowNormal = 1;

    [LibraryImport("shell32.dll", EntryPoint = "ShellExecuteExW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool ShellExecuteEx(Info* info);

    /// <summary>
    /// The item list of a path, owned by the caller (<c>CoTaskMemFree</c>); declared by hand with no bind context, which
    /// spares the COM interfaces CsWin32 would generate for one.
    /// </summary>
    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static unsafe partial int SHParseDisplayName(string name, nint bindContext, nint* itemList, uint attributesIn, uint* attributesOut);

    /// <summary>Opens the folder of <paramref name="folderItem"/> with it selected (no <paramref name="items"/>), or the folder with them selected.</summary>
    [LibraryImport("shell32.dll")]
    public static unsafe partial int SHOpenFolderAndSelectItems(nint folderItem, uint count, nint* items, uint flags);

    /// <summary><c>SHELLEXECUTEINFOW</c>; strings are borrowed for the call.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct Info
    {
        public uint Size;
        public uint Mask;
        public nint Window;
        public char* Verb;
        public char* File;
        public char* Parameters;
        public char* Directory;
        public int Show;
        public nint InstanceApp;
        public nint ItemIdList;
        public char* Class;
        public nint ClassKey;
        public uint HotKey;
        public nint IconOrMonitor;
        public nint Process;
    }
}
