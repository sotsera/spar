using System.Runtime.InteropServices;

namespace Spar.Linux.Interop;

/// <summary>
/// GTK 4's widgets for the browser's <c>prompt()</c> input window and WebKit's script dialogs answered later, checked
/// against the 4.14 headers of Ubuntu 24.04 (<c>gtkwindow.h</c>, <c>gtkbox.h</c>, <c>gtklabel.h</c>, <c>gtkentry.h</c>,
/// <c>gtkeditable.h</c>, <c>gtkbutton.h</c>) and WebKitGTK 6.0's <c>WebKitScriptDialog.h</c>. All on the loop thread.
/// </summary>
internal static unsafe partial class Gtk
{
    /// <summary><c>GTK_ORIENTATION_HORIZONTAL</c> and <c>GTK_ORIENTATION_VERTICAL</c>.</summary>
    public const int Horizontal = 0;

    public const int Vertical = 1;

    /// <summary><c>GTK_ALIGN_END</c>.</summary>
    public const int AlignEnd = 2;

    /// <summary><c>GDK_KEY_Escape</c>.</summary>
    public const uint KeyEscape = 0xff1b;

    private const string WebKitLibrary = "libwebkitgtk-6.0.so.4";

    [LibraryImport(Library)]
    public static partial void gtk_window_set_default_widget(nint window, nint widget);

    [LibraryImport(Library)]
    public static partial void gtk_window_set_resizable(nint window, int resizable);

    [LibraryImport(Library)]
    public static partial void gtk_window_set_destroy_with_parent(nint window, int setting);

    [LibraryImport(Library)]
    public static partial void gtk_box_append(nint box, nint child);

    /// <summary>A new label, floating.</summary>
    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint gtk_label_new(string? text);

    [LibraryImport(Library)]
    public static partial void gtk_label_set_wrap(nint label, int wrap);

    [LibraryImport(Library)]
    public static partial void gtk_label_set_xalign(nint label, float xalign);

    /// <summary>A new single-line entry, floating.</summary>
    [LibraryImport(Library)]
    public static partial nint gtk_entry_new();

    [LibraryImport(Library)]
    public static partial void gtk_entry_set_activates_default(nint entry, int setting);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial void gtk_editable_set_text(nint editable, string text);

    /// <summary>The text, owned by the editable: copy it before the widget goes.</summary>
    [LibraryImport(Library)]
    public static partial nint gtk_editable_get_text(nint editable);

    /// <summary>A new button whose label's underscore marks its access key, floating.</summary>
    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint gtk_button_new_with_mnemonic(string label);

    [LibraryImport(Library)]
    public static partial void gtk_widget_set_margin_top(nint widget, int margin);

    [LibraryImport(Library)]
    public static partial void gtk_widget_set_margin_bottom(nint widget, int margin);

    [LibraryImport(Library)]
    public static partial void gtk_widget_set_margin_start(nint widget, int margin);

    [LibraryImport(Library)]
    public static partial void gtk_widget_set_margin_end(nint widget, int margin);

    [LibraryImport(Library)]
    public static partial int gtk_widget_grab_focus(nint widget);

    /// <summary>A text of GTK's own translation domain (<c>gtk40</c>), in the user's language.</summary>
    [LibraryImport(Glib, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint g_dgettext(string domain, string text);

    /// <summary>Keeps the dialog past its <c>script-dialog</c> emission, which then waits for <see cref="webkit_script_dialog_close"/>.</summary>
    [LibraryImport(WebKitLibrary)]
    public static partial nint webkit_script_dialog_ref(nint dialog);

    [LibraryImport(WebKitLibrary)]
    public static partial void webkit_script_dialog_unref(nint dialog);

    /// <summary>Answers a kept dialog with what was set on it; the page's script goes on.</summary>
    [LibraryImport(WebKitLibrary)]
    public static partial void webkit_script_dialog_close(nint dialog);

    /// <summary><c>WebKitScriptDialogType</c>: 0 alert, 1 confirm, 2 prompt, 3 before-unload confirm.</summary>
    [LibraryImport(WebKitLibrary)]
    public static partial int webkit_script_dialog_get_dialog_type(nint dialog);

    /// <summary>The message, owned by the dialog.</summary>
    [LibraryImport(WebKitLibrary)]
    public static partial nint webkit_script_dialog_get_message(nint dialog);

    [LibraryImport(WebKitLibrary)]
    public static partial void webkit_script_dialog_confirm_set_confirmed(nint dialog, int confirmed);

    /// <summary>The prompt's default text, owned by the dialog.</summary>
    [LibraryImport(WebKitLibrary)]
    public static partial nint webkit_script_dialog_prompt_get_default_text(nint dialog);

    [LibraryImport(WebKitLibrary, StringMarshalling = StringMarshalling.Utf8)]
    public static partial void webkit_script_dialog_prompt_set_text(nint dialog, string text);
}

/// <summary>GObject's enums and GTK's accessible roles, for the prompt window's construct-only role. Loop thread.</summary>
internal static unsafe partial class GLib
{
    /// <summary>The enum's class, referenced for the process (classes of static types are never finalized).</summary>
    [LibraryImport(Gobject)]
    public static partial nint g_type_class_ref(nuint type);

    /// <summary>The value with this nick (<c>"dialog"</c>), owned by the class; null when there is none.</summary>
    [LibraryImport(Gobject, StringMarshalling = StringMarshalling.Utf8)]
    public static partial GEnumValue* g_enum_get_value_by_nick(nint enumClass, string nick);

    [LibraryImport(Gobject)]
    public static partial void g_value_set_enum(GValue* value, int enumValue);

    /// <summary><c>GEnumValue</c>: the value, its name and its nick.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct GEnumValue
    {
        public int Value;
        public nint Name;
        public nint Nick;
    }
}

/// <summary>GTK's window and accessible-role types.</summary>
internal static unsafe partial class Gtk
{
    [LibraryImport(Library)]
    public static partial nuint gtk_window_get_type();

    [LibraryImport(Library)]
    public static partial nuint gtk_accessible_role_get_type();
}
