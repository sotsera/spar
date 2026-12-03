using Spar.Hosting;
using Spar.Linux.Interop;

namespace Spar.Linux.SystemServices;

/// <summary>
/// <see cref="IPower.KeepAwake"/> on Linux (decision "M3f's decide-first questions", item 6): the desktop portal's
/// <c>Inhibit</c> with its suspend flag on the session bus, which the desktop's own idle handling honours, released by
/// closing its request; where no portal answers, logind's <c>idle</c> inhibitor in block mode, released by closing its
/// descriptor. Neither keeps the display on, and a sleep the user asks for still happens. Which one GNOME and KDE honour
/// for idle sleep is a check that needs the user at the PC. The calls wait for their answers, so a hold is taken on the
/// thread pool and the caller never waits.
/// </summary>
internal sealed class LinuxPower(HostLog log, string who) : Machine.INativePower
{
    private const string Portal = "org.freedesktop.portal.Desktop";
    private const string PortalPath = "/org/freedesktop/portal/desktop";

    /// <summary>The portal's flag 4: no suspend of the session (the desktop's idle suspend), and nothing about the display.</summary>
    private const uint InhibitSuspend = 4;

    public IDisposable Hold(string reason)
    {
        var hold = new AwakeHold(this, reason);
        _ = Task.Run(hold.Take);
        return hold;
    }

    /// <summary>The portal's inhibitor: the request's object path, or null when no portal took it.</summary>
    private unsafe string? TakePortal(string reason, out string problem)
    {
        var bus = DBus.Bus(GLib.BusSession, out problem);
        if (bus == 0)
        {
            return null;
        }

        try
        {
            var entry = GLib.g_variant_new_dict_entry(GLib.g_variant_new_string("reason"), GLib.g_variant_new_variant(GLib.g_variant_new_string(reason)));
            var options = GLib.g_variant_new_array(0, &entry, 1);
            var children = stackalloc nint[3] { GLib.g_variant_new_string(""), GLib.g_variant_new_uint32(InhibitSuspend), options };
            var reply = DBus.Call(bus, Portal, PortalPath, "org.freedesktop.portal.Inhibit", "Inhibit", GLib.g_variant_new_tuple(children, 3), out problem);
            if (reply == 0)
            {
                return null;
            }

            var request = DBus.FirstString(reply);
            GLib.g_variant_unref(reply);
            return request;
        }
        finally
        {
            GLib.g_object_unref(bus);
        }
    }

    /// <summary>Closes the portal's request, which ends its inhibitor.</summary>
    private static void ReleasePortal(string request)
    {
        var bus = DBus.Bus(GLib.BusSession, out _);
        if (bus == 0)
        {
            return;
        }

        var reply = DBus.Call(bus, Portal, request, "org.freedesktop.portal.Request", "Close", 0, out _);
        if (reply != 0)
        {
            GLib.g_variant_unref(reply);
        }

        GLib.g_object_unref(bus);
    }

    /// <summary>logind's idle inhibitor's descriptor, or -1.</summary>
    private int TakeLogind(string reason, out string problem)
    {
        var bus = DBus.Bus(GLib.BusSystem, out problem);
        if (bus == 0)
        {
            return -1;
        }

        try
        {
            return DBus.Inhibit(bus, "idle", who, reason, "block", out problem);
        }
        finally
        {
            GLib.g_object_unref(bus);
        }
    }

    private void Log(string line) => log.Info(line);

    private void Warn(string line) => log.Warn(line);

    /// <summary>One hold: taken on the pool, released by the first dispose, at once or as soon as it is taken.</summary>
    private sealed class AwakeHold(LinuxPower power, string reason) : IDisposable
    {
        private readonly Lock _gate = new();
        private string? _request;
        private int _descriptor = -1;
        private bool _taken;
        private bool _released;

        public void Take()
        {
            var request = power.TakePortal(reason, out var noPortal);
            var descriptor = -1;
            var noLogind = "";
            if (request is null)
            {
                descriptor = power.TakeLogind(reason, out noLogind);
            }

            bool released;
            lock (_gate)
            {
                _taken = true;
                released = _released;
                if (!released)
                {
                    _request = request;
                    _descriptor = descriptor;
                }
            }

            if (request is not null)
            {
                power.Log($"Keep awake: on ({reason}), through the desktop portal.");
            }
            else if (descriptor >= 0)
            {
                power.Log($"Keep awake: on ({reason}), through logind's idle inhibitor (no desktop portal: {noPortal}).");
            }
            else
            {
                power.Warn($"Keep awake: neither the desktop portal ({noPortal}) nor logind ({noLogind}) took it; the machine may sleep.");
            }

            if (released)
            {
                Release(request, descriptor);
            }
        }

        public void Dispose()
        {
            string? request;
            int descriptor;
            lock (_gate)
            {
                if (_released)
                {
                    return;
                }

                _released = true;
                if (!_taken)
                {
                    // Take releases it once it has it.
                    return;
                }

                request = _request;
                descriptor = _descriptor;
                _request = null;
                _descriptor = -1;
            }

            if (request is not null || descriptor >= 0)
            {
                _ = Task.Run(() => Release(request, descriptor));
            }
        }

        private void Release(string? request, int descriptor)
        {
            if (request is not null)
            {
                ReleasePortal(request);
            }

            if (descriptor >= 0)
            {
                _ = Libc.Close(descriptor);
            }

            if (request is not null || descriptor >= 0)
            {
                power.Log($"Keep awake: off ({reason}).");
            }
        }
    }
}
