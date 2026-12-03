using System.Runtime.InteropServices;

namespace Spar.Linux.Interop;

/// <summary>
/// The GDBus, GVariant and GIO calls of M3f's system services (logind's signals and inhibitors, the desktop portal's
/// inhibitor, GIO's network monitor), checked against the GLib 2.80 headers of Ubuntu 24.04.
/// </summary>
internal static unsafe partial class GLib
{
    /// <summary><c>G_BUS_TYPE_SYSTEM</c>; GIO reads its address from <c>DBUS_SYSTEM_BUS_ADDRESS</c> when it is set.</summary>
    public const int BusSystem = 1;

    [LibraryImport(Glib)]
    public static partial int g_variant_get_boolean(nint variant);

    /// <summary>The index of a <c>h</c> value in the message's file-descriptor list.</summary>
    [LibraryImport(Glib)]
    public static partial int g_variant_get_handle(nint variant);

    [LibraryImport(Glib)]
    public static partial nint g_variant_new_uint32(uint value);

    [LibraryImport(Glib)]
    public static partial nint g_variant_new_int64(long value);

    [LibraryImport(Glib)]
    public static partial nint g_variant_new_double(double value);

    [LibraryImport(Glib)]
    public static partial nint g_variant_new_boolean(int value);

    /// <summary>A floating <c>v</c> around <paramref name="value"/>, which it consumes if floating.</summary>
    [LibraryImport(Glib)]
    public static partial nint g_variant_new_variant(nint value);

    /// <summary>A floating dictionary entry, which consumes floating children.</summary>
    [LibraryImport(Glib)]
    public static partial nint g_variant_new_dict_entry(nint key, nint value);

    /// <summary>The value of <paramref name="key"/> in an <c>a{sv}</c>, if of <paramref name="type"/>; owned, or 0.</summary>
    [LibraryImport(Glib, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint g_variant_lookup_value(nint dictionary, string key, byte* type);

    /// <summary>
    /// <see cref="g_dbus_connection_call_sync"/> that also returns the reply's file descriptors in an owned
    /// <c>GUnixFDList</c> (<paramref name="outFdList"/>), which keeps them open until it is freed.
    /// </summary>
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint g_dbus_connection_call_with_unix_fd_list_sync(
        nint connection, string busName, string objectPath, string interfaceName, string methodName, nint parameters,
        nint replyType, int flags, int timeoutMilliseconds, nint fdList, nint* outFdList, nint cancellable, nint* error);

    /// <summary>A duplicate of the list's descriptor at <paramref name="index"/>, which the caller closes; -1 with an owned <c>GError</c>.</summary>
    [LibraryImport(Gio)]
    public static partial int g_unix_fd_list_get(nint list, int index, nint* error);

    /// <summary>The process's network monitor (the one WebKitGTK follows); not owned.</summary>
    [LibraryImport(Gio)]
    public static partial nint g_network_monitor_get_default();

    [LibraryImport(Gio)]
    public static partial int g_network_monitor_get_network_available(nint monitor);

    [LibraryImport(Gio)]
    public static partial int g_network_monitor_get_network_metered(nint monitor);
}
