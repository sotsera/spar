using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Spar.Notifications;
using Spar.Windows.Interop;

namespace Spar.Windows.Notifications;

/// <summary>
/// The app's toast activator (decision "The registration spike's proposals", items 1 and 2): a COM class the app
/// registers while it runs, under the CLSID <see cref="ToastActivatorId"/> derives from its id, so a click on one of its
/// toasts reaches the running process, and a click that finds it not running starts it with
/// <c>-ToastActivated -Embedding</c> and arrives here once it registered. Clicks arrive on COM's own threads; each is
/// read (<see cref="NotificationArguments"/>) and handed on, never handled here. Any process of the same user can call
/// it, so a click for another app id, or arguments Spar's toasts do not carry, are dropped.
/// </summary>
[GeneratedComClass]
internal sealed partial class ToastActivator : IClassFactory, INotificationActivationCallback
{
    private readonly string _appUserModelId;
    private readonly Action<NotificationActivation> _clicked;
    private readonly Action<string> _dropped;
    private int _startedByClick;
    private uint _cookie;

    /// <param name="appUserModelId">The app's AppUserModelID, which its toasts carry.</param>
    /// <param name="startedByClick">Whether this process was started by a click (<c>-ToastActivated</c>): its first click is the first launch's.</param>
    /// <param name="clicked">Hands a click on; called on a COM thread.</param>
    /// <param name="dropped">Logs a dropped click with why.</param>
    public ToastActivator(string appUserModelId, bool startedByClick, Action<NotificationActivation> clicked, Action<string> dropped)
    {
        _appUserModelId = appUserModelId;
        _startedByClick = startedByClick ? 1 : 0;
        _clicked = clicked;
        _dropped = dropped;
    }

    /// <summary>Registers the class object for the process's life, from the multithreaded apartment; COM keeps its own reference.</summary>
    public void Register(Guid clsid)
    {
        Marshal.ThrowExceptionForHR(ToastNative.CoInitializeEx(0, ToastNative.MultiThreaded));
        var unknown = Com.Expose(this);
        try
        {
            Marshal.ThrowExceptionForHR(ToastNative.CoRegisterClassObject(clsid, unknown, Toasts.ClsctxLocalServer, Toasts.RegclsMultipleUse, out _cookie));
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    /// <summary>Takes the class object back: later clicks start a new process, which hands over to this one or runs alone.</summary>
    public void Revoke()
    {
        var cookie = Interlocked.Exchange(ref _cookie, 0);
        if (cookie != 0)
        {
            _ = ToastNative.CoRevokeClassObject(cookie);
        }
    }

    public int CreateInstance(nint outer, in Guid iid, out nint instance)
    {
        instance = 0;
        if (outer != 0)
        {
            return Toasts.NoAggregation;
        }

        var unknown = Com.Expose(this);
        try
        {
            return Marshal.QueryInterface(unknown, iid, out instance);
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    public int LockServer(int lockServer) => 0;

    public int Activate(string appUserModelId, string? invokedArgs, nint data, uint count)
    {
        try
        {
            if (!string.Equals(appUserModelId, _appUserModelId, StringComparison.OrdinalIgnoreCase))
            {
                _dropped("it was for another app id");
                return 0;
            }

            if (NotificationArguments.Read(invokedArgs) is not { } click)
            {
                _dropped("its arguments are not ones Spar's toasts carry");
                return 0;
            }

            var first = Interlocked.Exchange(ref _startedByClick, 0) == 1;
            _clicked(new NotificationActivation(click.Id, click.Button, first));
        }
        catch (Exception exception)
        {
            // Nothing may escape into COM's thread; the click is lost, and the log says so.
            _dropped(exception.GetType().Name + ": " + exception.Message);
        }

        return 0;
    }
}
