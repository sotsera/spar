using System.Runtime.InteropServices;
using Spar.Hosting;
using Spar.Linux.Interop;

namespace Spar.Linux.SystemServices;

/// <summary>
/// The app's power and session events on Linux (decision "M3f's decide-first questions", item 6, and "M3f: the
/// system-services spike's proposals", item 5), from logind on the system bus: <c>PrepareForSleep</c> for sleep and wake,
/// with a delay inhibitor held while the app is awake and released once the event is handed on, and the session's
/// <c>LockedHint</c> for lock and unlock. It connects off the main loop; the signals then come on the main loop (they
/// are subscribed from a thread with no context of its own), where each is handed to the hub, which only queues it.
/// </summary>
internal sealed class LogindEvents : IDisposable
{
    private const string SessionInterface = "org.freedesktop.login1.Session";
    private const string Properties = "org.freedesktop.DBus.Properties";

    private readonly Machine.SystemEventHub _hub;
    private readonly HostLog _log;
    private readonly string _who;
    private readonly Lock _gate = new();
    private nint _bus;
    private uint _sleep;
    private uint _lock;
    private int _delay = -1;
    private bool? _locked;
    private bool _disposed;

    private LogindEvents(Machine.SystemEventHub hub, HostLog log, string who)
    {
        _hub = hub;
        _log = log;
        _who = who;
    }

    /// <summary>
    /// Connects to logind (never on the main loop: the calls wait for their answers): the delay inhibitor, the session's
    /// lock state and the two subscriptions. Without a system bus or logind, it logs why and raises nothing.
    /// </summary>
    public static LogindEvents Start(Machine.SystemEventHub hub, HostLog log, string who)
    {
        var events = new LogindEvents(hub, log, who);
        events.Connect();
        return events;
    }

    public void Dispose()
    {
        int delay;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            delay = _delay;
            _delay = -1;
        }

        if (delay >= 0)
        {
            _ = Libc.Close(delay);
        }

        if (_bus == 0)
        {
            return;
        }

        if (_sleep != 0)
        {
            GLib.g_dbus_connection_signal_unsubscribe(_bus, _sleep);
        }

        if (_lock != 0)
        {
            GLib.g_dbus_connection_signal_unsubscribe(_bus, _lock);
        }

        GLib.g_object_unref(_bus);
        _bus = 0;
    }

    private unsafe void Connect()
    {
        _bus = DBus.Bus(GLib.BusSystem, out var noBus);
        if (_bus == 0)
        {
            _log.Warn($"System events: no system bus ({noBus}); no sleep, wake, lock or unlock.");
            return;
        }

        _sleep = Subscribe(DBus.LogindManager, "PrepareForSleep", DBus.LogindPath, null, &OnPrepareForSleep);
        var sleep = TakeDelay(out var noDelay) ? "sleep and wake" : $"sleep and wake without a delay inhibitor ({noDelay})";

        var lockState = "no lock and unlock";
        if (SessionPath(out var noSession) is { } session)
        {
            var read = DBus.Call(_bus, DBus.Logind, session, Properties, "Get", Pair(SessionInterface, "LockedHint"), out var noHint);
            if (read != 0)
            {
                lock (_gate)
                {
                    _locked = DBus.FirstBoolean(read);
                }

                GLib.g_variant_unref(read);
                _lock = Subscribe(Properties, "PropertiesChanged", session, SessionInterface, &OnPropertiesChanged);
                lockState = "lock and unlock";
            }
            else
            {
                lockState = $"no lock and unlock ({noHint})";
            }
        }
        else
        {
            lockState = $"no lock and unlock ({noSession})";
        }

        _log.Step($"system events: {sleep}, {lockState}");
    }

    /// <summary>logind's session of this process: by its pid, then by <c>XDG_SESSION_ID</c>; null with the reason.</summary>
    private unsafe string? SessionPath(out string problem)
    {
        var children = stackalloc nint[1] { GLib.g_variant_new_uint32((uint)Environment.ProcessId) };
        var reply = DBus.Call(_bus, DBus.Logind, DBus.LogindPath, DBus.LogindManager, "GetSessionByPID", GLib.g_variant_new_tuple(children, 1), out problem);
        if (reply == 0 && Environment.GetEnvironmentVariable("XDG_SESSION_ID") is { Length: > 0 } id)
        {
            var byId = stackalloc nint[1] { GLib.g_variant_new_string(id) };
            reply = DBus.Call(_bus, DBus.Logind, DBus.LogindPath, DBus.LogindManager, "GetSession", GLib.g_variant_new_tuple(byId, 1), out problem);
        }

        if (reply == 0)
        {
            return null;
        }

        var path = DBus.FirstString(reply);
        GLib.g_variant_unref(reply);
        return path;
    }

    /// <summary>The delay inhibitor, so logind waits for the app's <see cref="SystemEvent.Suspending"/> (off the loop).</summary>
    private bool TakeDelay(out string problem)
    {
        var descriptor = DBus.Inhibit(_bus, "sleep", _who, "Tells the app the machine is about to sleep", "delay", out problem);
        if (descriptor < 0)
        {
            return false;
        }

        int previous;
        lock (_gate)
        {
            if (_disposed)
            {
                previous = descriptor;
            }
            else
            {
                previous = _delay;
                _delay = descriptor;
            }
        }

        if (previous >= 0)
        {
            _ = Libc.Close(previous);
        }

        return true;
    }

    /// <summary>The sleep may go on: the delay inhibitor closed (main loop).</summary>
    private void ReleaseDelay()
    {
        int delay;
        lock (_gate)
        {
            delay = _delay;
            _delay = -1;
        }

        if (delay >= 0)
        {
            _ = Libc.Close(delay);
        }
    }

    private void PrepareForSleep(bool starting)
    {
        if (starting)
        {
            Raise(new SystemEvent.Suspending());
            ReleaseDelay();
            return;
        }

        Raise(new SystemEvent.Resumed());
        _ = Task.Run(() =>
        {
            if (!TakeDelay(out var problem))
            {
                _log.Warn($"System events: the delay inhibitor was not taken again after the wake ({problem}).");
            }
        });
    }

    private void LockedChanged(bool locked)
    {
        lock (_gate)
        {
            if (_locked == locked || _disposed)
            {
                return;
            }

            _locked = locked;
        }

        Raise(locked ? new SystemEvent.Locked() : new SystemEvent.Unlocked());
    }

    private void Raise(SystemEvent systemEvent)
    {
        _log.Info($"System event: {Machine.SystemEventHub.PageName(systemEvent)}.");
        _hub.Raise(systemEvent);
    }

    /// <summary>A subscription whose data is a handle to this object, freed by GDBus once no callback can run.</summary>
    private unsafe uint Subscribe(
        string iface, string member, string path, string? arg0, delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint, void> callback)
    {
        var self = GCHandle.ToIntPtr(GCHandle.Alloc(this));
        return GLib.g_dbus_connection_signal_subscribe(
            _bus, DBus.Logind, iface, member, path, arg0!, 0, callback, self, (nint)(delegate* unmanaged<nint, void>)&FreeHandle);
    }

    private static unsafe nint Pair(string first, string second)
    {
        var children = stackalloc nint[2] { GLib.g_variant_new_string(first), GLib.g_variant_new_string(second) };
        return GLib.g_variant_new_tuple(children, 2);
    }

    [UnmanagedCallersOnly]
    private static void FreeHandle(nint data) => GCHandle.FromIntPtr(data).Free();

    /// <summary><c>PrepareForSleep(b)</c>: true as the sleep starts, false after the wake.</summary>
    [UnmanagedCallersOnly]
    private static void OnPrepareForSleep(nint connection, nint sender, nint path, nint iface, nint signal, nint parameters, nint data)
    {
        try
        {
            if (GCHandle.FromIntPtr(data).Target is not LogindEvents events)
            {
                return;
            }

            var child = GLib.g_variant_get_child_value(parameters, 0);
            var starting = GLib.g_variant_get_boolean(child) != 0;
            GLib.g_variant_unref(child);
            events.PrepareForSleep(starting);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Spar: logind's PrepareForSleep could not be handled: {exception}");
        }
    }

    /// <summary><c>PropertiesChanged(s, a{sv}, as)</c> of the session: its <c>LockedHint</c>, when it changed.</summary>
    [UnmanagedCallersOnly]
    private static unsafe void OnPropertiesChanged(nint connection, nint sender, nint path, nint iface, nint signal, nint parameters, nint data)
    {
        try
        {
            if (GCHandle.FromIntPtr(data).Target is not LogindEvents events)
            {
                return;
            }

            var changed = GLib.g_variant_get_child_value(parameters, 1);
            var boolean = stackalloc byte[2] { (byte)'b', 0 };
            var hint = GLib.g_variant_lookup_value(changed, "LockedHint", boolean);
            GLib.g_variant_unref(changed);
            if (hint == 0)
            {
                return;
            }

            var locked = GLib.g_variant_get_boolean(hint) != 0;
            GLib.g_variant_unref(hint);
            events.LockedChanged(locked);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Spar: the session's PropertiesChanged could not be handled: {exception}");
        }
    }
}
