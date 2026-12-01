using System.Runtime.InteropServices;
using Spar.Hosting;
using Spar.Linux.Interop;

namespace Spar.Linux.SystemServices;

/// <summary>
/// The network status on Linux (decision "M3f: the system-services spike's proposals", item 3): GIO's network monitor,
/// the one WebKitGTK follows, set up on the main loop, whose <c>network-changed</c> and <c>notify::network-metered</c>
/// then come there and only report to the app's status. .NET's <c>NetworkChange</c> ignores the loopback, so in a
/// namespace whose only route is through it, it said "no network" throughout; it is not used. Metered comes from
/// NetworkManager's backend; the netlink one reports never metered.
/// </summary>
internal sealed class LinuxNetwork
{
    private readonly MainLoop _ui;
    private readonly Machine.SparNetworkStatus _status;
    private readonly HostLog _log;
    private nint _monitor;
    private GCHandle _self;
    private nuint _changed;
    private nuint _metered;
    private NetworkStatus? _logged;

    private LinuxNetwork(MainLoop ui, Machine.SparNetworkStatus status, HostLog log)
    {
        _ui = ui;
        _status = status;
        _log = log;
    }

    /// <summary>Follows the monitor from the next turn of the main loop on (any thread).</summary>
    public static LinuxNetwork Start(MainLoop ui, Machine.SparNetworkStatus status, HostLog log)
    {
        var network = new LinuxNetwork(ui, status, log);
        ui.Post(network.Connect, "network monitor");
        return network;
    }

    /// <summary>Disconnects on the main loop, if it still runs (any thread).</summary>
    public void Stop() => _ui.Post(Disconnect, "network monitor");

    private unsafe void Connect()
    {
        _monitor = GLib.g_network_monitor_get_default();
        if (_monitor == 0)
        {
            _log.Warn("Network: GIO has no network monitor; reported as available.");
            return;
        }

        _self = GCHandle.Alloc(this);
        var data = GCHandle.ToIntPtr(_self);
        _changed = GLib.g_signal_connect_data(_monitor, "network-changed", (delegate* unmanaged<nint, int, nint, void>)&OnChanged, data, 0, 0);
        _metered = GLib.g_signal_connect_data(_monitor, "notify::network-metered", (delegate* unmanaged<nint, nint, nint, void>)&OnMetered, data, 0, 0);
        Read();
    }

    private void Disconnect()
    {
        if (_monitor == 0 || !_self.IsAllocated)
        {
            return;
        }

        GLib.g_signal_handler_disconnect(_monitor, _changed);
        GLib.g_signal_handler_disconnect(_monitor, _metered);
        _self.Free();
        _monitor = 0;
    }

    /// <summary>The monitor's status as the app's, logged when it differs from the last one logged (main loop).</summary>
    private void Read()
    {
        var available = GLib.g_network_monitor_get_network_available(_monitor) != 0;
        var metered = GLib.g_network_monitor_get_network_metered(_monitor) != 0;
        var status = new NetworkStatus(available, metered);
        if (status != _logged)
        {
            _logged = status;
            _log.Info($"Network: {(available ? "available" : "not available")}{(metered ? ", metered" : "")}.");
        }

        _status.Report(status);
    }

    [UnmanagedCallersOnly]
    private static void OnChanged(nint monitor, int available, nint data) => ReadFrom(data);

    [UnmanagedCallersOnly]
    private static void OnMetered(nint monitor, nint property, nint data) => ReadFrom(data);

    private static void ReadFrom(nint data)
    {
        try
        {
            if (GCHandle.FromIntPtr(data).Target is LinuxNetwork network && network._monitor != 0)
            {
                network.Read();
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Spar: the network monitor's change could not be read: {exception}");
        }
    }
}
