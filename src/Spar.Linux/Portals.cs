using Spar.Linux.Interop;

namespace Spar.Linux;

/// <summary>
/// Whether a desktop portal answers on the session bus: GTK's file and print dialogs go through it, and without it GTK
/// falls back to a chooser of its own (file dialogs) or fails late (the print dialog). Any thread but the loop's: it
/// waits for the bus, which may start the portal for it.
/// </summary>
internal static class Portals
{
    private const string Service = "org.freedesktop.portal.Desktop";
    private const string Path = "/org/freedesktop/portal/desktop";

    /// <summary>How long the check waits; the bus may start the portal for it.</summary>
    private const int WaitMilliseconds = 10_000;

    /// <summary>
    /// Why no portal answers for <paramref name="portalInterface"/> (such as <c>org.freedesktop.portal.Print</c>), or null
    /// when one does; <paramref name="what"/> names it in the reason ("file-chooser", "print").
    /// </summary>
    public static unsafe string? Missing(string portalInterface, string what)
    {
        nint error = 0;
        var bus = GLib.g_bus_get_sync(GLib.BusSession, 0, &error);
        if (bus == 0)
        {
            var message = GLib.ErrorMessage(error);
            GLib.g_error_free(error);
            return $"there is no session bus, so no {what} portal ({message}).";
        }

        try
        {
            var children = stackalloc nint[2];
            children[0] = GLib.g_variant_new_string(portalInterface);
            children[1] = GLib.g_variant_new_string("version");
            var parameters = GLib.g_variant_new_tuple(children, 2);
            var result = GLib.g_dbus_connection_call_sync(
                bus, Service, Path, "org.freedesktop.DBus.Properties", "Get", parameters, 0, 0, WaitMilliseconds, 0, &error);
            if (result == 0)
            {
                var message = GLib.ErrorMessage(error);
                GLib.g_error_free(error);
                return $"no {what} portal ({portalInterface}) answers on the session bus ({message}). Install xdg-desktop-portal with a backend for the desktop, such as xdg-desktop-portal-gtk.";
            }

            GLib.g_variant_unref(result);
            return null;
        }
        finally
        {
            GLib.g_object_unref(bus);
        }
    }
}
