using System.Runtime.InteropServices;

namespace SystemSpike;

[StructLayout(LayoutKind.Sequential)]
internal struct Rect
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;

    public override string ToString() => $"{Left},{Top},{Right},{Bottom}";
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PrintDialogEx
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
    public nint TemplateName;
    public nint Callback;
    public uint PropertyPageCount;
    public nint PropertyPages;
    public uint StartPage;
    public uint ResultAction;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PageRange
{
    public uint From;
    public uint To;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ReasonContext
{
    public uint Version;
    public uint Flags;
    public nint SimpleReasonString;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ConnectivityHint
{
    public int Level;
    public int Cost;
    public byte ApproachingDataLimit;
    public byte OverDataLimit;
    public byte Roaming;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PowerBroadcastSetting
{
    public Guid Setting;
    public uint DataLength;
    public byte Data;
}

[ComImport]
[Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ITaskbarList3
{
    [PreserveSig] int HrInit();
    [PreserveSig] int AddTab(nint window);
    [PreserveSig] int DeleteTab(nint window);
    [PreserveSig] int ActivateTab(nint window);
    [PreserveSig] int SetActiveAlt(nint window);
    [PreserveSig] int MarkFullscreenWindow(nint window, int fullscreen);
    [PreserveSig] int SetProgressValue(nint window, ulong completed, ulong total);
    [PreserveSig] int SetProgressState(nint window, int flags);
    [PreserveSig] int RegisterTab(nint tab, nint window);
    [PreserveSig] int UnregisterTab(nint tab);
    [PreserveSig] int SetTabOrder(nint tab, nint insertBefore);
    [PreserveSig] int SetTabActive(nint tab, nint window, uint reserved);
    [PreserveSig] int ThumbBarAddButtons(nint window, uint count, nint buttons);
    [PreserveSig] int ThumbBarUpdateButtons(nint window, uint count, nint buttons);
    [PreserveSig] int ThumbBarSetImageList(nint window, nint imageList);
    [PreserveSig] int SetOverlayIcon(nint window, nint icon, [MarshalAs(UnmanagedType.LPWStr)] string? description);
    [PreserveSig] int SetThumbnailTooltip(nint window, [MarshalAs(UnmanagedType.LPWStr)] string? tip);
    [PreserveSig] int SetThumbnailClip(nint window, nint clip);
}

[ComImport]
[Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
internal class TaskbarList;

internal static unsafe class Win32
{
    public const uint WmPowerBroadcast = 0x0218;
    public const uint WmWtsSessionChange = 0x02B1;
    public const uint WmQueryEndSession = 0x0011;
    public const uint WmEndSession = 0x0016;

    public static readonly Guid ConsoleDisplayState = new("6fe69556-704a-47a0-8f24-c28d936fda47");

    [DllImport("comdlg32.dll")] public static extern int PrintDlgExW(PrintDialogEx* dialog);
    [DllImport("comdlg32.dll")] public static extern uint CommDlgExtendedError();
    [DllImport("kernel32.dll")] public static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] public static extern int GlobalUnlock(nint memory);
    [DllImport("kernel32.dll")] public static extern nint GlobalFree(nint memory);

    [DllImport("user32.dll")] public static extern nint RegisterSuspendResumeNotification(nint recipient, uint flags);
    [DllImport("user32.dll")] public static extern nint RegisterPowerSettingNotification(nint recipient, Guid* setting, uint flags);
    [DllImport("wtsapi32.dll")] public static extern int WTSRegisterSessionNotification(nint window, uint flags);
    [DllImport("user32.dll")] public static extern int LockWorkStation();

    [DllImport("kernel32.dll", SetLastError = true)] public static extern nint PowerCreateRequest(ReasonContext* context);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern int PowerSetRequest(nint request, int type);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern int PowerClearRequest(nint request, int type);
    [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint flags);

    [DllImport("iphlpapi.dll")] public static extern int GetNetworkConnectivityHint(ConnectivityHint* hint);
    [DllImport("iphlpapi.dll")] public static extern int NotifyNetworkConnectivityHintChange(delegate* unmanaged<nint, ConnectivityHint, void> callback, nint context, byte initialNotification, nint* handle);
    [DllImport("iphlpapi.dll")] public static extern int CancelMibChangeNotify2(nint handle);

    [DllImport("user32.dll")] public static extern uint RegisterWindowMessageW([MarshalAs(UnmanagedType.LPWStr)] string name);
    [DllImport("user32.dll")] public static extern int GetWindowRect(nint window, Rect* rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern nint FindWindowW(string? className, string? title);
    [DllImport("user32.dll")] public static extern int EnumWindows(delegate* unmanaged<nint, nint, int> callback, nint parameter);
    [DllImport("user32.dll")] public static extern int IsWindowVisible(nint window);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint window, uint* process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(nint window, char* name, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(nint window, char* text, int count);
    [DllImport("user32.dll")] public static extern int SetForegroundWindow(nint window);
    [DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, nint extra);
    [DllImport("user32.dll")] public static extern int DestroyIcon(nint icon);

    public static void Press(byte key)
    {
        keybd_event(key, 0, 0, 0);
        keybd_event(key, 0, 2, 0);
    }

    public static string ClassName(nint window)
    {
        var buffer = stackalloc char[256];
        var length = GetClassNameW(window, buffer, 256);
        return new string(buffer, 0, length);
    }

    public static string Title(nint window)
    {
        var buffer = stackalloc char[256];
        var length = GetWindowTextW(window, buffer, 256);
        return new string(buffer, 0, length);
    }
}
