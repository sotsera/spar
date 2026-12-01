using System.Runtime.InteropServices;
using Spar.Linux.Interop;

namespace Spar.Linux.SystemServices;

/// <summary>
/// The D-Bus calls the system services share: a bus, a call that waits for its answer (never on the main loop), and
/// logind's inhibitor, whose descriptor is taken out of the reply's file list and the list freed at once (pitfall
/// "logind's inhibitor": the list keeps the original open, and the inhibitor with it, until it is freed).
/// </summary>
internal static class DBus
{
    public const string Logind = "org.freedesktop.login1";
    public const string LogindPath = "/org/freedesktop/login1";
    public const string LogindManager = "org.freedesktop.login1.Manager";

    /// <summary>How long a call waits for its answer: a D-Bus-activated service may need to start.</summary>
    public const int TimeoutMilliseconds = 5_000;

    /// <summary>
    /// The shared connection to the system or session bus, owned (<see cref="GLib.g_object_unref"/>); 0 with the reason
    /// when there is none.
    /// </summary>
    public static unsafe nint Bus(int busType, out string problem)
    {
        nint error = 0;
        var bus = GLib.g_bus_get_sync(busType, 0, &error);
        problem = bus == 0 ? TakeError(error) : "";
        return bus;
    }

    /// <summary>A method call and its owned reply; 0 with the D-Bus error's message.</summary>
    public static unsafe nint Call(nint bus, string name, string path, string iface, string method, nint parameters, out string problem)
    {
        nint error = 0;
        var reply = GLib.g_dbus_connection_call_sync(bus, name, path, iface, method, parameters, 0, 0, TimeoutMilliseconds, 0, &error);
        problem = reply == 0 ? TakeError(error) : "";
        return reply;
    }

    /// <summary>
    /// logind's <c>Inhibit</c>: <paramref name="what"/> (<c>sleep</c>, <c>idle</c>) in <paramref name="mode"/>
    /// (<c>delay</c>, <c>block</c>); the descriptor, held until it is closed, or -1 with the reason.
    /// </summary>
    public static unsafe int Inhibit(nint bus, string what, string who, string why, string mode, out string problem)
    {
        var children = stackalloc nint[4]
        {
            GLib.g_variant_new_string(what), GLib.g_variant_new_string(who), GLib.g_variant_new_string(why), GLib.g_variant_new_string(mode),
        };
        var parameters = GLib.g_variant_new_tuple(children, 4);
        nint error = 0;
        nint list = 0;
        var reply = GLib.g_dbus_connection_call_with_unix_fd_list_sync(
            bus, Logind, LogindPath, LogindManager, "Inhibit", parameters, 0, 0, TimeoutMilliseconds, 0, &list, 0, &error);
        if (reply == 0)
        {
            problem = TakeError(error);
            return -1;
        }

        try
        {
            if (list == 0)
            {
                problem = "logind's answer carried no descriptor";
                return -1;
            }

            var handle = GLib.g_variant_get_child_value(reply, 0);
            var index = GLib.g_variant_get_handle(handle);
            GLib.g_variant_unref(handle);
            var descriptor = GLib.g_unix_fd_list_get(list, index, &error);
            problem = descriptor < 0 ? TakeError(error) : "";
            return descriptor;
        }
        finally
        {
            // The list holds the original descriptor: freed now, so closing the duplicate releases the inhibitor.
            if (list != 0)
            {
                GLib.g_object_unref(list);
            }

            GLib.g_variant_unref(reply);
        }
    }

    /// <summary>The string of the first child of a reply, such as an object path; null when it has none.</summary>
    public static unsafe string? FirstString(nint reply)
    {
        var child = GLib.g_variant_get_child_value(reply, 0);
        try
        {
            return Marshal.PtrToStringUTF8(GLib.g_variant_get_string(child, null));
        }
        finally
        {
            GLib.g_variant_unref(child);
        }
    }

    /// <summary>The boolean in the first child of a reply, inside its <c>v</c> when it has one.</summary>
    public static bool FirstBoolean(nint reply)
    {
        var child = GLib.g_variant_get_child_value(reply, 0);
        var inner = GLib.g_variant_get_variant(child);
        GLib.g_variant_unref(child);
        try
        {
            return GLib.g_variant_get_boolean(inner) != 0;
        }
        finally
        {
            GLib.g_variant_unref(inner);
        }
    }

    /// <summary>The message of an owned <c>GError</c>, which is freed.</summary>
    public static string TakeError(nint error)
    {
        if (error == 0)
        {
            return "no reason given";
        }

        var message = GLib.ErrorMessage(error);
        GLib.g_error_free(error);
        return message;
    }
}
