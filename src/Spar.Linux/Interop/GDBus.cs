using System.Runtime.InteropServices;

namespace Spar.Linux.Interop;

/// <summary>
/// The GDBus and GVariant calls of the tray (a StatusNotifierItem with its dbusmenu, exported on the session bus;
/// checked against the GLib 2.80 and GTK 4.14 headers of Ubuntu 24.04), and GDK's PNG decoding for its icon. Exported
/// objects and watched names call back in the default main context, the main loop's, when they are set up from a thread
/// that pushed no context of its own.
/// </summary>
internal static unsafe partial class GLib
{
    private const string Gtk4 = "libgtk-4.so.1";

    /// <summary><c>G_BUS_NAME_OWNER_FLAGS_DO_NOT_QUEUE</c>: the name is taken now or not at all.</summary>
    public const int OwnNameDoNotQueue = 4;

    /// <summary>
    /// <c>GDBusInterfaceVTable</c>: the method call, property get and property set callbacks, then eight pointers of
    /// padding, which GDBus reads as zero.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct InterfaceVTable
    {
        public delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint, nint, void> MethodCall;
        public delegate* unmanaged<nint, nint, nint, nint, nint, nint*, nint, nint> GetProperty;
        public nint SetProperty;
        public fixed long Padding[8];
    }

    /// <summary>Parsed introspection data; owned, <see cref="g_dbus_node_info_unref"/>.</summary>
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint g_dbus_node_info_new_for_xml(string xml, nint* error);

    /// <summary>An interface of the node, owned by the node.</summary>
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint g_dbus_node_info_lookup_interface(nint info, string name);

    [LibraryImport(Gio)]
    public static partial void g_dbus_node_info_unref(nint info);

    /// <summary>
    /// Exports an object; <paramref name="vtable"/> must outlive the registration. Returns its id, or 0 with an owned
    /// <c>GError</c>. <paramref name="freeData"/> runs once no callback can run any more.
    /// </summary>
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    public static partial uint g_dbus_connection_register_object(
        nint connection, string objectPath, nint interfaceInfo, InterfaceVTable* vtable, nint data,
        delegate* unmanaged<nint, void> freeData, nint* error);

    [LibraryImport(Gio)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool g_dbus_connection_unregister_object(nint connection, uint registration);

    /// <summary>Takes a well-known name on the connection, with no callbacks; the id for <see cref="g_bus_unown_name"/>.</summary>
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    public static partial uint g_bus_own_name_on_connection(
        nint connection, string name, int flags, nint acquired, nint lost, nint data, nint freeData);

    [LibraryImport(Gio)]
    public static partial void g_bus_unown_name(uint owner);

    /// <summary>Watches a name: <paramref name="appeared"/> when it has an owner, at once if it has one now, <paramref name="vanished"/> when it has none.</summary>
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    public static partial uint g_bus_watch_name_on_connection(
        nint connection, string name, int flags, delegate* unmanaged<nint, nint, nint, nint, void> appeared,
        delegate* unmanaged<nint, nint, nint, void> vanished, nint data, delegate* unmanaged<nint, void> freeData);

    [LibraryImport(Gio)]
    public static partial void g_bus_unwatch_name(uint watcher);

    /// <summary>Emits a signal; consumes a floating <paramref name="parameters"/>.</summary>
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool g_dbus_connection_emit_signal(
        nint connection, string? destination, string objectPath, string interfaceName, string signalName, nint parameters, nint* error);

    /// <summary>A method call whose answer nobody waits for (no callback); consumes a floating <paramref name="parameters"/>.</summary>
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    public static partial void g_dbus_connection_call(
        nint connection, string busName, string objectPath, string interfaceName, string methodName, nint parameters,
        nint replyType, int flags, int timeoutMilliseconds, nint cancellable, nint callback, nint data);

    /// <summary>Answers a method call; consumes a floating <paramref name="parameters"/>, and the invocation.</summary>
    [LibraryImport(Gio)]
    public static partial void g_dbus_method_invocation_return_value(nint invocation, nint parameters);

    /// <summary>Answers a method call with an error; consumes the invocation.</summary>
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    public static partial void g_dbus_method_invocation_return_dbus_error(nint invocation, string errorName, string message);

    /// <summary>A value from GVariant's text format, its type inferred; owned (not floating), 0 with an owned <c>GError</c>.</summary>
    [LibraryImport(Glib, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint g_variant_parse(nint type, string text, nint limit, nint endPointer, nint* error);

    /// <summary>The value's type, such as <c>(sa{sv})</c>; borrowed UTF-8.</summary>
    [LibraryImport(Glib)]
    public static partial nint g_variant_get_type_string(nint value);

    /// <summary>
    /// A value from GVariant's text format, owned by the caller (not floating: a call taking it adds its own reference).
    /// The texts are Spar's own, so a failure to parse is a bug and throws.
    /// </summary>
    public static nint Parse(string text)
    {
        nint error = 0;
        var value = g_variant_parse(0, text, 0, 0, &error);
        if (value == 0)
        {
            var message = ErrorMessage(error);
            g_error_free(error);
            throw new InvalidOperationException($"The D-Bus value '{text}' did not parse: {message}");
        }

        return value;
    }

    [LibraryImport(Glib)]
    public static partial nint g_variant_new_int32(int value);

    /// <summary>A floating array of fixed-size elements, copied from <paramref name="elements"/>; <paramref name="type"/> is the element type's string, such as "y".</summary>
    [LibraryImport(Glib)]
    public static partial nint g_variant_new_fixed_array(byte* type, void* elements, nuint count, nuint elementSize);

    /// <summary>A floating array of <paramref name="children"/>, consumed if floating; their type when <paramref name="childType"/> is 0.</summary>
    [LibraryImport(Glib)]
    public static partial nint g_variant_new_array(nint childType, nint* children, nuint count);

    [LibraryImport(Glib)]
    public static partial int g_variant_get_int32(nint variant);

    [LibraryImport(Glib)]
    public static partial nuint g_variant_n_children(nint variant);

    /// <summary>The value in GVariant's text format; owned, <see cref="TakeString"/>.</summary>
    [LibraryImport(Glib)]
    public static partial nint g_variant_print(nint value, int typeAnnotate);

    /// <summary>Takes the floating reference of a value, so the caller owns it: for one handed out twice.</summary>
    [LibraryImport(Glib)]
    public static partial nint g_variant_ref_sink(nint variant);

    /// <summary>GDK's decoder of PNG, JPEG and TIFF bytes; an owned texture, or 0 with an owned <c>GError</c>.</summary>
    [LibraryImport(Gtk4)]
    public static partial nint gdk_texture_new_from_bytes(nint bytes, nint* error);

    [LibraryImport(Gtk4)]
    public static partial int gdk_texture_get_width(nint texture);

    [LibraryImport(Gtk4)]
    public static partial int gdk_texture_get_height(nint texture);

    /// <summary>The texture's pixels as Cairo's ARGB32: premultiplied, in the machine's byte order (B, G, R, A here).</summary>
    [LibraryImport(Gtk4)]
    public static partial void gdk_texture_download(nint texture, byte* data, nuint stride);
}
