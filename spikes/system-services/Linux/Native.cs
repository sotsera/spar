using System.Runtime.InteropServices;

namespace SystemSpike;

[StructLayout(LayoutKind.Sequential)]
internal struct GValue
{
    public nuint Type;
    public long Data0;
    public long Data1;
}

// The probe's own declarations, only what it calls.
internal static unsafe class Native
{
    private const string GLib = "libglib-2.0.so.0";
    private const string GObject = "libgobject-2.0.so.0";
    private const string Gio = "libgio-2.0.so.0";
    private const string Gtk = "libgtk-4.so.1";
    private const string WebKit = "libwebkitgtk-6.0.so.4";
    private const string Jsc = "libjavascriptcoregtk-6.0.so.1";
    private const string X11 = "libX11.so.6";
    private const string XTest = "libXtst.so.6";
    private const string Libc = "libc";

    [DllImport(GLib)] public static extern nint g_main_loop_new(nint context, int running);
    [DllImport(GLib)] public static extern void g_main_loop_run(nint loop);
    [DllImport(GLib)] public static extern void g_main_loop_quit(nint loop);
    [DllImport(GLib)] public static extern uint g_idle_add(delegate* unmanaged<nint, int> function, nint data);
    [DllImport(GLib)] public static extern uint g_timeout_add(uint interval, delegate* unmanaged<nint, int> function, nint data);
    [DllImport(GLib)] public static extern void g_free(nint memory);
    [DllImport(GLib)] public static extern nint g_variant_new_string(string text);
    [DllImport(GLib)] public static extern nint g_variant_new_uint32(uint value);
    [DllImport(GLib)] public static extern nint g_variant_new_tuple(nint* children, nuint count);
    [DllImport(GLib)] public static extern nint g_variant_get_child_value(nint value, nuint index);
    [DllImport(GLib)] public static extern int g_variant_get_boolean(nint value);
    [DllImport(GLib)] public static extern int g_variant_get_handle(nint value);
    [DllImport(GLib)] public static extern nint g_variant_get_string(nint value, nint length);
    [DllImport(GLib)] public static extern nint g_variant_lookup_value(nint dictionary, string key, nint type);
    [DllImport(GLib)] public static extern void g_variant_unref(nint value);
    [DllImport(GLib)] public static extern nint g_variant_type_new(string type);
    [DllImport(GLib)] public static extern nint g_variant_print(nint value, int annotate);

    [DllImport(GObject)] public static extern ulong g_signal_connect_data(nint instance, string signal, nint handler, nint data, nint destroy, int flags);
    [DllImport(GObject)] public static extern nint g_object_new_with_properties(nuint type, uint count, nint* names, GValue* values);
    [DllImport(GObject)] public static extern GValue* g_value_init(GValue* value, nuint type);
    [DllImport(GObject)] public static extern void g_value_set_object(GValue* value, nint instance);
    [DllImport(GObject)] public static extern void g_value_unset(GValue* value);
    [DllImport(GObject)] public static extern void g_object_unref(nint instance);
    [DllImport(GObject)] public static extern void g_object_get(nint instance, string property, int* value, nint end);

    [DllImport(Gio)] public static extern nint g_network_monitor_get_default();
    [DllImport(Gio)] public static extern int g_network_monitor_get_network_available(nint monitor);
    [DllImport(Gio)] public static extern int g_network_monitor_get_network_metered(nint monitor);
    [DllImport(Gio)] public static extern int g_network_monitor_get_connectivity(nint monitor);
    [DllImport(Gio)] public static extern nint g_bus_get_sync(int type, nint cancellable, nint* error);
    [DllImport(Gio)] public static extern uint g_dbus_connection_signal_subscribe(nint connection, string? sender, string? iface, string? member, string? path, string? arg0, int flags, delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint, void> callback, nint data, nint destroy);
    [DllImport(Gio)] public static extern nint g_dbus_connection_call_sync(nint connection, string name, string path, string iface, string method, nint parameters, nint replyType, int flags, int timeout, nint cancellable, nint* error);
    [DllImport(Gio)] public static extern nint g_dbus_connection_call_with_unix_fd_list_sync(nint connection, string name, string path, string iface, string method, nint parameters, nint replyType, int flags, int timeout, nint fdList, nint* outFdList, nint cancellable, nint* error);
    [DllImport(Gio)] public static extern int g_unix_fd_list_get(nint list, int index, nint* error);

    [DllImport(Gtk)] public static extern int gtk_init_check();
    [DllImport(Gtk)] public static extern nint gtk_print_dialog_new();
    [DllImport(Gtk)] public static extern void gtk_print_dialog_setup(nint dialog, nint parent, nint cancellable, delegate* unmanaged<nint, nint, nint, void> callback, nint data);
    [DllImport(Gtk)] public static extern nint gtk_print_dialog_setup_finish(nint dialog, nint result, nint* error);
    [DllImport(Gtk)] public static extern nint gtk_window_get_toplevels();
    [DllImport(Gtk)] public static extern nint gtk_window_get_title(nint window);
    [DllImport(Gtk)] public static extern int gtk_window_is_active(nint window);
    [DllImport(Gtk)] public static extern int gtk_widget_get_visible(nint widget);
    [DllImport(Gio)] public static extern uint g_list_model_get_n_items(nint model);
    [DllImport(Gio)] public static extern nint g_list_model_get_item(nint model, uint index);
    [DllImport(Gtk)] public static extern nint gtk_window_new();
    [DllImport(Gtk)] public static extern void gtk_window_set_default_size(nint window, int width, int height);
    [DllImport(Gtk)] public static extern void gtk_window_set_title(nint window, string title);
    [DllImport(Gtk)] public static extern void gtk_window_set_child(nint window, nint child);
    [DllImport(Gtk)] public static extern void gtk_window_present(nint window);
    [DllImport(Gtk)] public static extern nint gtk_print_settings_new();
    [DllImport(Gtk)] public static extern void gtk_print_settings_set(nint settings, string key, string? value);
    [DllImport(Gtk)] public static extern nint gtk_print_settings_get(nint settings, string key);
    [DllImport(Gtk)] public static extern nint gtk_print_settings_get_printer(nint settings);
    [DllImport(Gtk)] public static extern nint gtk_page_setup_new();
    [DllImport(Gtk)] public static extern void gtk_page_setup_set_orientation(nint setup, int orientation);
    [DllImport(Gtk)] public static extern void gtk_page_setup_set_paper_size(nint setup, nint size);
    [DllImport(Gtk)] public static extern void gtk_page_setup_set_top_margin(nint setup, double margin, int unit);
    [DllImport(Gtk)] public static extern void gtk_page_setup_set_bottom_margin(nint setup, double margin, int unit);
    [DllImport(Gtk)] public static extern void gtk_page_setup_set_left_margin(nint setup, double margin, int unit);
    [DllImport(Gtk)] public static extern void gtk_page_setup_set_right_margin(nint setup, double margin, int unit);
    [DllImport(Gtk)] public static extern nint gtk_paper_size_new(string name);

    [DllImport(WebKit)] public static extern nint webkit_network_session_new(string dataDirectory, string cacheDirectory);
    [DllImport(WebKit)] public static extern nuint webkit_network_session_get_type();
    [DllImport(WebKit)] public static extern nuint webkit_web_view_get_type();
    [DllImport(WebKit)] public static extern nint webkit_user_content_manager_new();
    [DllImport(WebKit)] public static extern nuint webkit_user_content_manager_get_type();
    [DllImport(WebKit)] public static extern int webkit_user_content_manager_register_script_message_handler(nint manager, string name, nint world);
    [DllImport(WebKit)] public static extern void webkit_web_view_load_html(nint view, string html, string baseUri);
    [DllImport(WebKit)] public static extern void webkit_web_view_evaluate_javascript(nint view, string script, nint length, nint world, nint sourceUri, nint cancellable, nint callback, nint data);
    [DllImport(WebKit)] public static extern nint webkit_web_view_get_settings(nint view);
    [DllImport(WebKit)] public static extern void webkit_settings_set_print_backgrounds(nint settings, int print);
    [DllImport(WebKit)] public static extern nint webkit_print_operation_new(nint view);
    [DllImport(WebKit)] public static extern void webkit_print_operation_set_print_settings(nint operation, nint settings);
    [DllImport(WebKit)] public static extern nint webkit_print_operation_get_print_settings(nint operation);
    [DllImport(WebKit)] public static extern void webkit_print_operation_set_page_setup(nint operation, nint setup);
    [DllImport(WebKit)] public static extern int webkit_print_operation_run_dialog(nint operation, nint parent);
    [DllImport(WebKit)] public static extern void webkit_print_operation_print(nint operation);

    [DllImport(Jsc)] public static extern nint jsc_value_to_string(nint value);

    [DllImport(X11)] public static extern int XInitThreads();
    [DllImport(X11)] public static extern nint XOpenDisplay(nint name);
    [DllImport(X11)] public static extern int XFlush(nint display);
    [DllImport(X11)] public static extern byte XKeysymToKeycode(nint display, ulong keysym);
    [DllImport(XTest)] public static extern int XTestFakeKeyEvent(nint display, uint keycode, int press, ulong delay);

    [DllImport(Libc)] public static extern int close(int fd);

    public static string? TakeString(nint text)
    {
        if (text == 0)
        {
            return null;
        }

        var value = Marshal.PtrToStringUTF8(text);
        g_free(text);
        return value;
    }

    public static string? Borrowed(nint text) => text == 0 ? null : Marshal.PtrToStringUTF8(text);
}
