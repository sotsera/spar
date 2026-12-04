#if TOAST
using System.Runtime.InteropServices;

namespace RegProbe;

/// <summary>
/// A toast through Windows.UI.Notifications with no projection: activation factories from combase and the interfaces'
/// slots called through function pointers (IUnknown 0–2, IInspectable 3–5, then each interface's own methods).
/// </summary>
internal static unsafe class Toasts
{
    private static readonly Guid XmlDocumentIO = new("6CD0E74E-EE65-4489-9EBF-CA43E87BA637");
    private static readonly Guid XmlDocument = new("F7F3A506-1E87-42D6-BCFB-B8C809FA5494");
    private static readonly Guid ManagerStatics = new("50AC103F-D235-4598-BBEF-98FE4D1A3AD4");
    private static readonly Guid NotificationFactory = new("04124B20-82C6-4229-B109-FD9ED4662B53");
    private static readonly Guid Notification2 = new("9DFB9FD1-143A-490E-90BF-B9FBA7132DE7");

    public static string Show(string aumid, string mode, string tag)
    {
        // The process's identity, as Spar's host sets it (com mode relies on it matching the activator's AUMID).
        Native.SetCurrentProcessExplicitAppUserModelID(aumid);

        var scheme = Identity.PackageFullName() is null ? Registration.Protocol : "sparreg-msix";
        var xml = mode == "protocol"
            ? $"""
              <toast activationType="protocol" launch="{scheme}:toast?tag={tag}&amp;part=body">
                <visual><binding template="ToastGeneric"><text>RegProbe {tag}</text><text>Protocol activation</text></binding></visual>
                <actions><action content="Open" activationType="protocol" arguments="{scheme}:toast?tag={tag}&amp;part=button" /></actions>
              </toast>
              """
            : $"""
              <toast launch="tag={tag}&amp;part=body">
                <visual><binding template="ToastGeneric"><text>RegProbe {tag}</text><text>COM activation</text></binding></visual>
                <actions><action content="Open" arguments="tag={tag}&amp;part=button" /></actions>
              </toast>
              """;

        var document = Activate("Windows.Data.Xml.Dom.XmlDocument");
        var documentIO = Query(document, XmlDocumentIO);
        using (var text = new HString(xml))
        {
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(documentIO, 6))(documentIO, text.Handle), "LoadXml");
        }

        var documentInterface = Query(document, XmlDocument);
        var factory = Factory("Windows.UI.Notifications.ToastNotification", NotificationFactory);
        nint toast;
        Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(factory, 6))(factory, documentInterface, &toast), "CreateToastNotification");

        var toast2 = Query(toast, Notification2);
        using (var tagText = new HString(tag))
        {
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(toast2, 6))(toast2, tagText.Handle), "put_Tag");
        }

        var manager = Factory("Windows.UI.Notifications.ToastNotificationManager", ManagerStatics);
        nint notifier;
        using (var id = new HString(aumid))
        {
            Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(manager, 7))(manager, id.Handle, &notifier), "CreateToastNotifierWithId");
        }

        int setting;
        var settingResult = ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(notifier, 8))(notifier, &setting);
        Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(notifier, 6))(notifier, toast), "Show");

        foreach (var pointer in new[] { notifier, manager, toast2, toast, factory, documentInterface, documentIO, document })
        {
            Marshal.Release(pointer);
        }

        // NotificationSetting: 0 Enabled, 1 DisabledForApplication, 2 DisabledForUser, 3 DisabledByGroupPolicy, 4 DisabledByManifest.
        return $"shown, setting {(settingResult == 0 ? setting.ToString() : $"error 0x{settingResult:X8}")}";
    }

    private static nint Activate(string className)
    {
        using var name = new HString(className);
        Check(Native.RoActivateInstance(name.Handle, out var instance), "RoActivateInstance " + className);
        return instance;
    }

    private static nint Factory(string className, Guid iid)
    {
        using var name = new HString(className);
        Check(Native.RoGetActivationFactory(name.Handle, iid, out var factory), "RoGetActivationFactory " + className);
        return factory;
    }

    private static nint Query(nint unknown, Guid iid)
    {
        Check(Marshal.QueryInterface(unknown, iid, out var result), "QueryInterface " + iid);
        return result;
    }

    private static void* Slot(nint instance, int slot) => (*(void***)instance)[slot];

    private static void Check(int result, string what)
    {
        if (result < 0)
        {
            throw new InvalidOperationException($"{what} failed: 0x{result:X8}");
        }
    }

    private readonly struct HString : IDisposable
    {
        public HString(string text)
        {
            Check(Native.WindowsCreateString(text, (uint)text.Length, out var handle), "WindowsCreateString");
            Handle = handle;
        }

        public nint Handle { get; }

        public void Dispose() => Native.WindowsDeleteString(Handle);
    }
}
#endif
