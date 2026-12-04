#if TOAST
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RegProbe;

/// <summary>
/// The toast activator: a COM class object (IClassFactory) whose instances implement INotificationActivationCallback,
/// registered with CoRegisterClassObject while the app runs. A click on a toast of the app's AUMID then calls Activate
/// in this process; when it is not running, COM starts it through the LocalServer32 key and waits for the registration.
/// Hand-made vtables of unmanaged function pointers; both objects live for the process, so AddRef and Release count
/// nothing.
/// </summary>
internal static unsafe class ToastActivator
{
    private static readonly Guid Unknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid ClassFactory = new("00000001-0000-0000-C000-000000000046");
    private static readonly Guid ActivationCallback = new("53E31837-6600-4A81-9395-75CFFE746F94");

    private static nint s_factory;
    private static nint s_callback;

    public static void Serve(TimeSpan time)
    {
        s_factory = Make(
            (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&FactoryQuery,
            (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&AddRef,
            (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&Release,
            (nint)(delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)&CreateInstance,
            (nint)(delegate* unmanaged[Stdcall]<nint, int, int>)&LockServer);
        s_callback = Make(
            (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&CallbackQuery,
            (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&AddRef,
            (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&Release,
            (nint)(delegate* unmanaged[Stdcall]<nint, char*, char*, nint, uint, int>)&Activate);

        var result = Native.CoRegisterClassObject(Registration.ActivatorClsid, s_factory, 4, 1, out var cookie);
        Log.Write(new() { ["event"] = "serving", ["result"] = $"0x{result:X8}", ["seconds"] = time.TotalSeconds.ToString() });
        Thread.Sleep(time);
        Native.CoRevokeClassObject(cookie);
        Log.Write(new() { ["event"] = "served" });
    }

    private static nint Make(params nint[] slots)
    {
        var table = (nint*)NativeMemory.Alloc((nuint)(slots.Length * sizeof(nint)));
        for (var i = 0; i < slots.Length; i++)
        {
            table[i] = slots[i];
        }

        var instance = (nint*)NativeMemory.Alloc((nuint)sizeof(nint));
        *instance = (nint)table;
        return (nint)instance;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FactoryQuery(nint self, Guid* iid, nint* result)
    {
        if (*iid == Unknown || *iid == ClassFactory)
        {
            *result = self;
            return 0;
        }

        *result = 0;
        return unchecked((int)0x80004002);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CallbackQuery(nint self, Guid* iid, nint* result)
    {
        if (*iid == Unknown || *iid == ActivationCallback)
        {
            *result = self;
            return 0;
        }

        *result = 0;
        return unchecked((int)0x80004002);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRef(nint self) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Release(nint self) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateInstance(nint self, nint outer, Guid* iid, nint* result)
    {
        if (outer != 0)
        {
            *result = 0;
            return unchecked((int)0x80040110);
        }

        if (*iid == Unknown || *iid == ActivationCallback)
        {
            *result = s_callback;
            return 0;
        }

        *result = 0;
        return unchecked((int)0x80004002);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int LockServer(nint self, int locked) => 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Activate(nint self, char* aumid, char* arguments, nint data, uint count)
    {
        Log.Write(new()
        {
            ["event"] = "activated",
            ["aumid"] = new string(aumid),
            ["arguments"] = new string(arguments),
            ["inputs"] = count.ToString(),
        });
        return 0;
    }
}
#endif
