using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Spar.Hosting;
using Spar.Windows.Interop;

namespace Spar.Windows.SystemServices;

/// <summary>
/// The network status on Windows (decision "M3f: the system-services spike's proposals", item 3): the connectivity hint,
/// read at start (<c>GetNetworkConnectivityHint</c>) and followed (<c>NotifyNetworkConnectivityHintChange</c>), whose
/// callback comes on a thread of the system's and only reports to the app's status. .NET's <c>NetworkChange</c> counts
/// virtual adapters without a gateway as a network, so it is not used. Available is a level of local or internet
/// access (constrained internet included: a captive portal still is a network); metered is a fixed or variable cost.
/// </summary>
internal sealed class WindowsNetwork : IDisposable
{
    private readonly Machine.SparNetworkStatus _status;
    private readonly HostLog _log;
    private readonly Lock _gate = new();
    private GCHandle _self;
    private nint _notification;
    private NetworkStatus? _logged;

    private WindowsNetwork(Machine.SparNetworkStatus status, HostLog log)
    {
        _status = status;
        _log = log;
    }

    /// <summary>Reads the hint and follows it from now on (any thread but the UI thread: about 1–2 ms).</summary>
    public static unsafe WindowsNetwork Start(Machine.SparNetworkStatus status, HostLog log)
    {
        var monitor = new WindowsNetwork(status, log);
        SystemNotifications.ConnectivityHint hint;
        var read = SystemNotifications.GetNetworkConnectivityHint(&hint);
        if (read == 0)
        {
            monitor.Report(hint);
        }
        else
        {
            log.Warn($"Network: the connectivity hint could not be read (error {read}); reported as available.");
        }

        monitor._self = GCHandle.Alloc(monitor);
        nint handle;
        var followed = SystemNotifications.NotifyNetworkConnectivityHintChange(
            &OnHint, (void*)GCHandle.ToIntPtr(monitor._self), initialNotification: 0, &handle);
        if (followed == 0)
        {
            monitor._notification = handle;
        }
        else
        {
            monitor._self.Free();
            log.Warn($"Network: changes cannot be followed (error {followed}); the status stays as read at start.");
        }

        return monitor;
    }

    /// <summary>Ends the notification; once it returns no callback runs.</summary>
    public void Dispose()
    {
        var notification = Interlocked.Exchange(ref _notification, 0);
        if (notification == 0)
        {
            return;
        }

        _ = SystemNotifications.CancelMibChangeNotify2(notification);
        _self.Free();
    }

    /// <summary>The level and cost as the app's status, logged when it differs from the last one logged.</summary>
    private void Report(SystemNotifications.ConnectivityHint hint)
    {
        var available = hint.Level is not (SystemNotifications.LevelNone or SystemNotifications.LevelHidden);
        var metered = hint.Cost is SystemNotifications.CostFixed or SystemNotifications.CostVariable;
        var status = new NetworkStatus(available, metered);
        lock (_gate)
        {
            if (status != _logged)
            {
                _logged = status;
                _log.Info($"Network: {(available ? "available" : "not available")}{(metered ? ", metered" : "")} (level {hint.Level}, cost {hint.Cost}).");
            }
        }

        _status.Report(status);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe void OnHint(void* context, SystemNotifications.ConnectivityHint hint)
    {
        try
        {
            if (GCHandle.FromIntPtr((nint)context).Target is WindowsNetwork monitor)
            {
                monitor.Report(hint);
            }
        }
        catch (Exception exception)
        {
            // Nothing may unwind into the system's thread; the crash handler would take it for the app's failure.
            Console.Error.WriteLine($"Spar: the network callback failed: {exception}");
        }
    }
}
