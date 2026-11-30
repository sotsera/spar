using System.Runtime.InteropServices;

namespace Spar.Windows.Interop;

/// <summary>
/// <c>Shell_NotifyIconW</c> and <c>NOTIFYICONDATAW</c> from the Windows SDK's um/shellapi.h, declared by hand: CsWin32
/// generates them only for one CPU architecture, since 32-bit Windows packs the structure differently. Spar ships 64-bit
/// executables only (x64 and Arm64), where the structure is naturally aligned and 976 bytes long (checked by a test).
/// </summary>
internal static partial class NotifyIcon
{
    public const uint Add = 0;
    public const uint Modify = 1;
    public const uint Delete = 2;
    public const uint SetVersion = 4;

    public const uint FlagMessage = 0x01;
    public const uint FlagIcon = 0x02;
    public const uint FlagTip = 0x04;
    public const uint FlagGuid = 0x20;
    public const uint FlagShowTip = 0x80;

    /// <summary><c>NOTIFYICON_VERSION_4</c>: the click's event in the low word of <c>lParam</c>, its point in <c>wParam</c>.</summary>
    public const uint Version4 = 4;

    /// <summary><c>NIN_SELECT</c> (<c>WM_USER</c>): a click, or Space and Enter on the icon.</summary>
    public const uint Select = 0x400;

    /// <summary><c>NIN_KEYSELECT</c> (<c>NIN_SELECT | NINF_KEY</c>): Enter on the icon with the keyboard.</summary>
    public const uint KeySelect = 0x401;

    public const int TipLength = 128;

    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool Shell_NotifyIcon(uint message, Data* data);

    /// <summary><c>NOTIFYICONDATAW</c>, the balloon's fields unused.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct Data
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public nint Icon;
        public fixed char Tip[TipLength];
        public uint State;
        public uint StateMask;
        public fixed char Info[256];

        /// <summary>The union of <c>uTimeout</c> and <c>uVersion</c>.</summary>
        public uint Version;
        public fixed char InfoTitle[64];
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }
}
