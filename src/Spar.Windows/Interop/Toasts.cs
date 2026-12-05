using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Spar.Windows.Interop;

// Toasts without a projection (decisions "CsWinRT 3.0 preview: not now" and "The registration spike's proposals", item
// 5): the WinRT interfaces of the Windows SDK's winrt/windows.ui.notifications.h and winrt/windows.data.xml.dom.h,
// declared flat as the WebView2 ones are, each listing every slot from 3 (IInspectable's 3–5 as placeholders), and the
// activator's COM interfaces from um/unknwnbase.h and um/notificationactivationcallback.h. Every method that hands out
// an interface returns a raw pointer holding one reference the caller owns (Com.Take). Strings cross as HSTRING handles
// (WinRtString), which the callee only borrows.

internal static class Toasts
{
    public const string XmlDocumentClass = "Windows.Data.Xml.Dom.XmlDocument";
    public const string NotificationClass = "Windows.UI.Notifications.ToastNotification";
    public const string ManagerClass = "Windows.UI.Notifications.ToastNotificationManager";

    /// <summary><c>CLSCTX_LOCAL_SERVER</c>: the activator answers other processes, the notification platform's.</summary>
    public const uint ClsctxLocalServer = 0x4;

    /// <summary><c>REGCLS_MULTIPLEUSE</c>: one registration answers every click while the app runs.</summary>
    public const uint RegclsMultipleUse = 1;

    /// <summary><c>CLASS_E_NOAGGREGATION</c>.</summary>
    public const int NoAggregation = unchecked((int)0x80040110);

    /// <summary><c>E_NOINTERFACE</c>.</summary>
    public const int NoInterface = unchecked((int)0x80004002);

    // The IIDs Spar passes itself (the [Guid] attributes below give the rest), so nothing looks a type's GUID up at run time.
    public static readonly Guid IidXmlDocument = new("f7f3a506-1e87-42d6-bcfb-b8c809fa5494");
    public static readonly Guid IidNotificationFactory = new("04124b20-82c6-4229-b109-fd9ed4662b53");
    public static readonly Guid IidManagerStatics = new("50ac103f-d235-4598-bbef-98fe4d1a3ad4");
    public static readonly Guid IidManagerStatics2 = new("7ab93c52-0e48-4750-ba9d-1a4113981847");
    public static readonly Guid IidActivationCallback = new("53e31837-6600-4a81-9395-75cffe746f94");
}

/// <summary>The combase and ole32 functions the toasts and their activator need.</summary>
internal static partial class ToastNative
{
    /// <summary><c>COINIT_MULTITHREADED</c>.</summary>
    public const uint MultiThreaded = 0x0;

    [LibraryImport("combase")]
    internal static partial int RoActivateInstance(nint activatableClassId, out nint instance);

    [LibraryImport("combase")]
    internal static partial int RoGetActivationFactory(nint activatableClassId, in Guid iid, out nint factory);

    [LibraryImport("combase", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int WindowsCreateString(string source, uint length, out nint hstring);

    [LibraryImport("combase")]
    internal static partial int WindowsDeleteString(nint hstring);

    [LibraryImport("ole32")]
    internal static partial int CoInitializeEx(nint reserved, uint coInit);

    [LibraryImport("ole32")]
    internal static partial int CoRegisterClassObject(in Guid clsid, nint unknown, uint context, uint flags, out uint cookie);

    [LibraryImport("ole32")]
    internal static partial int CoRevokeClassObject(uint cookie);
}

/// <summary>An HSTRING the caller owns, deleted on dispose; the WinRT calls only borrow it.</summary>
internal readonly struct WinRtString : IDisposable
{
    public WinRtString(string text)
    {
        Marshal.ThrowExceptionForHR(ToastNative.WindowsCreateString(text, (uint)text.Length, out var handle));
        Handle = handle;
    }

    public nint Handle { get; }

    public void Dispose()
    {
        if (Handle != 0)
        {
            _ = ToastNative.WindowsDeleteString(Handle);
        }
    }
}

/// <summary><c>IXmlDocumentIO</c>: <c>LoadXml</c> (6).</summary>
[GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("6cd0e74e-ee65-4489-9ebf-ca43e87ba637")]
internal partial interface IXmlDocumentIO
{
    [PreserveSig] int Slot003_GetIids();
    [PreserveSig] int Slot004_GetRuntimeClassName();
    [PreserveSig] int Slot005_GetTrustLevel();

    void LoadXml(nint xml);
}

/// <summary><c>IToastNotificationFactory</c>: <c>CreateToastNotification</c> (6), from an <c>IXmlDocument</c>.</summary>
[GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("04124b20-82c6-4229-b109-fd9ed4662b53")]
internal partial interface IToastNotificationFactory
{
    [PreserveSig] int Slot003_GetIids();
    [PreserveSig] int Slot004_GetRuntimeClassName();
    [PreserveSig] int Slot005_GetTrustLevel();

    nint CreateToastNotification(nint content);
}

/// <summary><c>IToastNotification2</c>: <c>put_Tag</c> (6) and <c>put_Group</c> (8).</summary>
[GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("9dfb9fd1-143a-490e-90bf-b9fba7132de7")]
internal partial interface IToastNotification2
{
    [PreserveSig] int Slot003_GetIids();
    [PreserveSig] int Slot004_GetRuntimeClassName();
    [PreserveSig] int Slot005_GetTrustLevel();

    void PutTag(nint value);

    [PreserveSig] int Slot007_GetTag();

    void PutGroup(nint value);
}

/// <summary><c>IToastNotificationManagerStatics</c>: <c>CreateToastNotifierWithId</c> (7).</summary>
[GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("50ac103f-d235-4598-bbef-98fe4d1a3ad4")]
internal partial interface IToastNotificationManagerStatics
{
    [PreserveSig] int Slot003_GetIids();
    [PreserveSig] int Slot004_GetRuntimeClassName();
    [PreserveSig] int Slot005_GetTrustLevel();
    [PreserveSig] int Slot006_CreateToastNotifier();

    nint CreateToastNotifierWithId(nint applicationId);
}

/// <summary><c>IToastNotificationManagerStatics2</c>: <c>get_History</c> (6).</summary>
[GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("7ab93c52-0e48-4750-ba9d-1a4113981847")]
internal partial interface IToastNotificationManagerStatics2
{
    [PreserveSig] int Slot003_GetIids();
    [PreserveSig] int Slot004_GetRuntimeClassName();
    [PreserveSig] int Slot005_GetTrustLevel();

    nint GetHistory();
}

/// <summary><c>IToastNotifier</c>: <c>Show</c> (6).</summary>
[GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("75927b93-03f3-41ec-91d3-6e5bac1b38e7")]
internal partial interface IToastNotifier
{
    [PreserveSig] int Slot003_GetIids();
    [PreserveSig] int Slot004_GetRuntimeClassName();
    [PreserveSig] int Slot005_GetTrustLevel();

    void Show(nint notification);
}

/// <summary><c>IToastNotificationHistory</c>: <c>RemoveGroupedTagWithId</c> (8).</summary>
[GeneratedComInterface(Options = ComInterfaceOptions.ComObjectWrapper)]
[Guid("5caddc63-01d3-4c97-986f-0533483fee14")]
internal partial interface IToastNotificationHistory
{
    [PreserveSig] int Slot003_GetIids();
    [PreserveSig] int Slot004_GetRuntimeClassName();
    [PreserveSig] int Slot005_GetTrustLevel();
    [PreserveSig] int Slot006_RemoveGroup();
    [PreserveSig] int Slot007_RemoveGroupWithId();

    void RemoveGroupedTagWithId(nint tag, nint group, nint applicationId);
}

/// <summary><c>IClassFactory</c>, implemented by the activator: <c>CreateInstance</c> (3) and <c>LockServer</c> (4).</summary>
[GeneratedComInterface]
[Guid("00000001-0000-0000-c000-000000000046")]
internal partial interface IClassFactory
{
    [PreserveSig]
    int CreateInstance(nint outer, in Guid iid, out nint instance);

    [PreserveSig]
    int LockServer(int lockServer);
}

/// <summary>
/// <c>INotificationActivationCallback</c>, implemented by the activator: <c>Activate</c> (3), with the toast's or the
/// button's arguments and the user's input (<c>NOTIFICATION_USER_INPUT_DATA</c>, unused: Spar's toasts ask for none).
/// </summary>
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("53e31837-6600-4a81-9395-75cffe746f94")]
internal partial interface INotificationActivationCallback
{
    [PreserveSig]
    int Activate(string appUserModelId, string? invokedArgs, nint data, uint count);
}
