using System.Runtime.InteropServices;

namespace MenusSpike;

[StructLayout(LayoutKind.Sequential)]
internal struct GValue
{
    public nuint Type;
    public long Data0;
    public long Data1;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GdkRectangle
{
    public int X;
    public int Y;
    public int Width;
    public int Height;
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

    [DllImport(GLib)] public static extern nint g_main_loop_new(nint context, int running);
    [DllImport(GLib)] public static extern void g_main_loop_run(nint loop);
    [DllImport(GLib)] public static extern void g_main_loop_quit(nint loop);
    [DllImport(GLib)] public static extern uint g_idle_add(delegate* unmanaged<nint, int> function, nint data);
    [DllImport(GLib)] public static extern uint g_timeout_add(uint interval, delegate* unmanaged<nint, int> function, nint data);
    [DllImport(GLib)] public static extern void g_free(nint memory);
    [DllImport(GLib)] public static extern void g_error_free(nint error);

    [DllImport(GObject)] public static extern ulong g_signal_connect_data(nint instance, string signal, nint handler, nint data, nint destroy, int flags);
    [DllImport(GObject)] public static extern nint g_object_new_with_properties(nuint type, uint count, nint* names, GValue* values);
    [DllImport(GObject)] public static extern GValue* g_value_init(GValue* value, nuint type);
    [DllImport(GObject)] public static extern void g_value_set_object(GValue* value, nint instance);
    [DllImport(GObject)] public static extern void g_value_unset(GValue* value);
    [DllImport(GObject)] public static extern void g_object_unref(nint instance);
    [DllImport(GObject)] public static extern nint g_object_ref(nint instance);

    [DllImport(Gio)] public static extern nint g_menu_new();
    [DllImport(Gio)] public static extern void g_menu_append(nint menu, string label, string action);
    [DllImport(Gio)] public static extern void g_menu_append_section(nint menu, nint label, nint section);
    [DllImport(Gio)] public static extern void g_menu_append_submenu(nint menu, string label, nint submenu);
    [DllImport(Gio)] public static extern nint g_simple_action_group_new();
    [DllImport(Gio)] public static extern nint g_simple_action_new(string name, nint parameterType);
    [DllImport(Gio)] public static extern void g_simple_action_set_enabled(nint action, int enabled);
    [DllImport(Gio)] public static extern void g_action_map_add_action(nint map, nint action);

    [DllImport(Gtk)] public static extern int gtk_init_check();
    [DllImport(Gtk)] public static extern nint gtk_window_new();
    [DllImport(Gtk)] public static extern void gtk_window_set_default_size(nint window, int width, int height);
    [DllImport(Gtk)] public static extern void gtk_window_set_title(nint window, string title);
    [DllImport(Gtk)] public static extern void gtk_window_set_child(nint window, nint child);
    [DllImport(Gtk)] public static extern void gtk_window_present(nint window);
    [DllImport(Gtk)] public static extern void gtk_window_set_transient_for(nint window, nint parent);
    [DllImport(Gtk)] public static extern void gtk_window_set_modal(nint window, int modal);
    [DllImport(Gtk)] public static extern void gtk_window_destroy(nint window);
    [DllImport(Gtk)] public static extern nint gtk_native_get_surface(nint native);
    [DllImport(Gtk)] public static extern ulong gdk_x11_surface_get_xid(nint surface);
    [DllImport(Gtk)] public static extern void gtk_widget_insert_action_group(nint widget, string name, nint group);
    [DllImport(Gtk)] public static extern void gtk_widget_set_parent(nint widget, nint parent);
    [DllImport(Gtk)] public static extern void gtk_widget_unparent(nint widget);
    [DllImport(Gtk)] public static extern int gtk_widget_grab_focus(nint widget);
    [DllImport(Gtk)] public static extern void gtk_widget_set_halign(nint widget, int align);
    [DllImport(Gtk)] public static extern nint gtk_popover_menu_new_from_model(nint model);
    [DllImport(Gtk)] public static extern void gtk_popover_set_pointing_to(nint popover, GdkRectangle* rectangle);
    [DllImport(Gtk)] public static extern void gtk_popover_set_has_arrow(nint popover, int hasArrow);
    [DllImport(Gtk)] public static extern void gtk_popover_set_position(nint popover, int position);
    [DllImport(Gtk)] public static extern void gtk_popover_popup(nint popover);
    [DllImport(Gtk)] public static extern void gtk_popover_popdown(nint popover);
    [DllImport(Gtk)] public static extern nuint gtk_alert_dialog_get_type();
    [DllImport(Gtk)] public static extern void gtk_alert_dialog_set_message(nint dialog, string message);
    [DllImport(Gtk)] public static extern void gtk_alert_dialog_set_buttons(nint dialog, nint* labels);
    [DllImport(Gtk)] public static extern void gtk_alert_dialog_set_cancel_button(nint dialog, int button);
    [DllImport(Gtk)] public static extern void gtk_alert_dialog_set_default_button(nint dialog, int button);
    [DllImport(Gtk)] public static extern void gtk_alert_dialog_set_modal(nint dialog, int modal);
    [DllImport(Gtk)] public static extern void gtk_alert_dialog_choose(nint dialog, nint parent, nint cancellable, delegate* unmanaged<nint, nint, nint, void> callback, nint data);
    [DllImport(Gtk)] public static extern int gtk_alert_dialog_choose_finish(nint dialog, nint result, nint* error);
    [DllImport(Gtk)] public static extern nint gtk_box_new(int orientation, int spacing);
    [DllImport(Gtk)] public static extern void gtk_box_append(nint box, nint child);
    [DllImport(Gtk)] public static extern nint gtk_label_new(string text);
    [DllImport(Gtk)] public static extern nint gtk_entry_new();
    [DllImport(Gtk)] public static extern void gtk_editable_set_text(nint editable, string text);
    [DllImport(Gtk)] public static extern nint gtk_editable_get_text(nint editable);
    [DllImport(Gtk)] public static extern nint gtk_button_new_with_label(string label);
    [DllImport(Gtk)] public static extern void gtk_widget_set_margin_start(nint widget, int margin);
    [DllImport(Gtk)] public static extern void gtk_widget_set_margin_end(nint widget, int margin);
    [DllImport(Gtk)] public static extern void gtk_widget_set_margin_top(nint widget, int margin);
    [DllImport(Gtk)] public static extern void gtk_widget_set_margin_bottom(nint widget, int margin);

    [DllImport(WebKit)] public static extern nint webkit_network_session_new(string dataDirectory, string cacheDirectory);
    [DllImport(WebKit)] public static extern nuint webkit_network_session_get_type();
    [DllImport(WebKit)] public static extern nuint webkit_web_view_get_type();
    [DllImport(WebKit)] public static extern nint webkit_user_content_manager_new();
    [DllImport(WebKit)] public static extern nuint webkit_user_content_manager_get_type();
    [DllImport(WebKit)] public static extern int webkit_user_content_manager_register_script_message_handler(nint manager, string name, nint world);
    [DllImport(WebKit)] public static extern void webkit_web_view_load_html(nint view, string html, string baseUri);
    [DllImport(WebKit)] public static extern void webkit_web_view_evaluate_javascript(nint view, string script, nint length, nint world, nint sourceUri, nint cancellable, nint callback, nint data);
    [DllImport(WebKit)] public static extern nint webkit_script_dialog_ref(nint dialog);
    [DllImport(WebKit)] public static extern void webkit_script_dialog_unref(nint dialog);
    [DllImport(WebKit)] public static extern void webkit_script_dialog_close(nint dialog);
    [DllImport(WebKit)] public static extern int webkit_script_dialog_get_dialog_type(nint dialog);
    [DllImport(WebKit)] public static extern nint webkit_script_dialog_get_message(nint dialog);
    [DllImport(WebKit)] public static extern void webkit_script_dialog_confirm_set_confirmed(nint dialog, int confirmed);
    [DllImport(WebKit)] public static extern nint webkit_script_dialog_prompt_get_default_text(nint dialog);
    [DllImport(WebKit)] public static extern void webkit_script_dialog_prompt_set_text(nint dialog, string text);

    [DllImport(Jsc)] public static extern nint jsc_value_to_string(nint value);

    [DllImport(X11)] public static extern int XInitThreads();
    [DllImport(X11)] public static extern nint XOpenDisplay(nint name);
    [DllImport(X11)] public static extern int XFlush(nint display);
    [DllImport(X11)] public static extern byte XKeysymToKeycode(nint display, ulong keysym);
    [DllImport(X11)] public static extern ulong XDefaultRootWindow(nint display);
    [DllImport(X11)] public static extern int XTranslateCoordinates(nint display, ulong source, ulong destination, int x, int y, out int destinationX, out int destinationY, out ulong child);
    [DllImport(XTest)] public static extern int XTestFakeMotionEvent(nint display, int screen, int x, int y, ulong delay);
    [DllImport(XTest)] public static extern int XTestFakeButtonEvent(nint display, uint button, int press, ulong delay);
    [DllImport(XTest)] public static extern int XTestFakeKeyEvent(nint display, uint keycode, int press, ulong delay);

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
