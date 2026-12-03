using System.Runtime.InteropServices;

namespace Spar.Windows.Interop;

/// <summary>
/// The power, session and network notifications of M3f, declared by hand from the Windows SDK's um/winuser.h,
/// um/WtsApi32.h, um/winbase.h, um/minwinbase.h, shared/nldef.h and shared/netioapi.h, with their documented values.
/// </summary>
internal static unsafe partial class SystemNotifications
{
    /// <summary><c>WM_POWERBROADCAST</c>; its <c>wParam</c> is the event.</summary>
    public const uint PowerBroadcast = 0x0218;

    /// <summary><c>PBT_APMSUSPEND</c>: the system is about to sleep; about 2 s to handle it.</summary>
    public const uint ApmSuspend = 0x0004;

    /// <summary><c>PBT_APMRESUMESUSPEND</c>: resumed, and the user is present (it follows the automatic one).</summary>
    public const uint ApmResumeSuspend = 0x0007;

    /// <summary><c>PBT_APMRESUMEAUTOMATIC</c>: resumed, sent on every wake.</summary>
    public const uint ApmResumeAutomatic = 0x0012;

    /// <summary><c>WM_WTSSESSION_CHANGE</c>; its <c>wParam</c> is the change.</summary>
    public const uint SessionChange = 0x02B1;

    /// <summary><c>WTS_SESSION_LOCK</c>.</summary>
    public const uint SessionLock = 0x7;

    /// <summary><c>WTS_SESSION_UNLOCK</c>.</summary>
    public const uint SessionUnlock = 0x8;

    /// <summary><c>DEVICE_NOTIFY_WINDOW_HANDLE</c>: the recipient is a window, which gets <c>WM_POWERBROADCAST</c>.</summary>
    public const uint DeviceNotifyWindowHandle = 0;

    /// <summary><c>NOTIFY_FOR_THIS_SESSION</c>: only the session the window belongs to.</summary>
    public const uint NotifyForThisSession = 0;

    /// <summary><c>POWER_REQUEST_CONTEXT_VERSION</c>.</summary>
    public const uint PowerRequestContextVersion = 0;

    /// <summary><c>POWER_REQUEST_CONTEXT_SIMPLE_STRING</c>: the reason is one string, shown by <c>powercfg /requests</c>.</summary>
    public const uint PowerRequestContextSimpleString = 0x1;

    /// <summary><c>PowerRequestSystemRequired</c>: no idle sleep; the display may still turn off.</summary>
    public const int PowerRequestSystemRequired = 1;

    /// <summary><c>NL_NETWORK_CONNECTIVITY_LEVEL_HINT</c>'s values.</summary>
    public const int LevelUnknown = 0;
    public const int LevelNone = 1;
    public const int LevelLocalAccess = 2;
    public const int LevelInternetAccess = 3;
    public const int LevelConstrainedInternetAccess = 4;
    public const int LevelHidden = 5;

    /// <summary><c>NL_NETWORK_CONNECTIVITY_COST_HINT</c>'s values.</summary>
    public const int CostUnknown = 0;
    public const int CostUnrestricted = 1;
    public const int CostFixed = 2;
    public const int CostVariable = 3;

    /// <summary>A handle to pass on, or null with the last error set.</summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial nint RegisterSuspendResumeNotification(nint recipient, uint flags);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterSuspendResumeNotification(nint handle);

    [LibraryImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool WTSRegisterSessionNotification(nint window, uint flags);

    [LibraryImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool WTSUnRegisterSessionNotification(nint window);

    /// <summary>The request's handle, or <c>INVALID_HANDLE_VALUE</c> (-1) with the last error set.</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial nint PowerCreateRequest(ReasonContext* context);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PowerSetRequest(nint request, int requestType);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PowerClearRequest(nint request, int requestType);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(nint handle);

    /// <summary>A Win32 error code; 0 (<c>NO_ERROR</c>) on success.</summary>
    [LibraryImport("iphlpapi.dll")]
    public static partial uint GetNetworkConnectivityHint(ConnectivityHint* hint);

    /// <summary>
    /// Calls <paramref name="callback"/> on a thread of the system's at each change, until
    /// <see cref="CancelMibChangeNotify2"/>; a Win32 error code.
    /// </summary>
    [LibraryImport("iphlpapi.dll")]
    public static partial uint NotifyNetworkConnectivityHintChange(
        delegate* unmanaged[Stdcall]<void*, ConnectivityHint, void> callback, void* context, byte initialNotification, nint* handle);

    /// <summary>Ends a notification; it returns once no callback runs. Never called from the callback.</summary>
    [LibraryImport("iphlpapi.dll")]
    public static partial uint CancelMibChangeNotify2(nint handle);

    /// <summary>
    /// <c>REASON_CONTEXT</c> with a simple string: the version, the flags, then the union whose largest member (the
    /// detailed reason: a module, an id, a count and a pointer) makes it 32 bytes on 64-bit Windows.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 32)]
    public struct ReasonContext
    {
        [FieldOffset(0)]
        public uint Version;

        [FieldOffset(4)]
        public uint Flags;

        [FieldOffset(8)]
        public char* SimpleReasonString;
    }

    /// <summary><c>NL_NETWORK_CONNECTIVITY_HINT</c>: 12 bytes, three <c>BOOLEAN</c>s after the two enums.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ConnectivityHint
    {
        public int Level;
        public int Cost;
        public byte ApproachingDataLimit;
        public byte OverDataLimit;
        public byte Roaming;
    }
}
