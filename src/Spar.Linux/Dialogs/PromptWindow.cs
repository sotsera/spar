using System.Runtime.InteropServices;
using Spar.Linux.Interop;

namespace Spar.Linux;

/// <summary>
/// The browser's <c>prompt()</c> as a small modal window over the app's window (decision "The menus and tray design,
/// from the menus-tray spike", item 7): the message, an entry with the default text, Cancel and OK with GTK's own labels
/// in the user's language. Return is OK; Escape, Cancel and closing are Cancel. Shown on the loop without a nested loop;
/// destroyed with its parent, which answers Cancel.
/// </summary>
internal sealed class PromptWindow
{
    private readonly TaskCompletionSource<string?> _answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private nint _window;
    private nint _entry;
    private GCHandle _self;

    private PromptWindow()
    {
    }

    /// <summary>The text when OK was chosen; null for Cancel.</summary>
    public Task<string?> Answer => _answered.Task;

    /// <summary>Shows the window over <paramref name="parent"/> (loop thread).</summary>
    public static unsafe PromptWindow Show(nint parent, string title, string message, string defaultText)
    {
        var prompt = new PromptWindow();
        prompt._self = GCHandle.Alloc(prompt);
        var self = GCHandle.ToIntPtr(prompt._self);

        var window = DialogWindow();
        prompt._window = window;
        Gtk.gtk_window_set_title(window, title);
        Gtk.gtk_window_set_transient_for(window, parent);
        Gtk.gtk_window_set_modal(window, 1);
        Gtk.gtk_window_set_destroy_with_parent(window, 1);
        Gtk.gtk_window_set_resizable(window, 0);
        Gtk.gtk_window_set_default_size(window, 360, -1);

        var box = Gtk.gtk_box_new(Gtk.Vertical, 12);
        Gtk.gtk_widget_set_margin_top(box, 18);
        Gtk.gtk_widget_set_margin_bottom(box, 18);
        Gtk.gtk_widget_set_margin_start(box, 18);
        Gtk.gtk_widget_set_margin_end(box, 18);
        var label = Gtk.gtk_label_new(message);
        Gtk.gtk_label_set_wrap(label, 1);
        Gtk.gtk_label_set_xalign(label, 0);
        Gtk.gtk_box_append(box, label);

        prompt._entry = Gtk.gtk_entry_new();
        Gtk.gtk_editable_set_text(prompt._entry, defaultText);
        Gtk.gtk_entry_set_activates_default(prompt._entry, 1);
        Gtk.gtk_box_append(box, prompt._entry);

        var buttons = Gtk.gtk_box_new(Gtk.Horizontal, 6);
        Gtk.gtk_widget_set_halign(buttons, Gtk.AlignEnd);
        var cancel = Gtk.gtk_button_new_with_mnemonic(GtkText("_Cancel"));
        var ok = Gtk.gtk_button_new_with_mnemonic(GtkText("_OK"));
        Gtk.gtk_widget_add_css_class(ok, "suggested-action");
        Gtk.gtk_box_append(buttons, cancel);
        Gtk.gtk_box_append(buttons, ok);
        Gtk.gtk_box_append(box, buttons);
        Gtk.gtk_window_set_child(window, box);
        Gtk.gtk_window_set_default_widget(window, ok);

        _ = GLib.g_signal_connect_data(ok, "clicked", (delegate* unmanaged<nint, nint, void>)&OnOk, self, 0, 0);
        _ = GLib.g_signal_connect_data(cancel, "clicked", (delegate* unmanaged<nint, nint, void>)&OnCancel, self, 0, 0);
        _ = GLib.g_signal_connect_data(window, "destroy", (delegate* unmanaged<nint, nint, void>)&OnDestroy, self, 0, 0);
        var keys = Gtk.gtk_event_controller_key_new();
        _ = GLib.g_signal_connect_data(keys, "key-pressed", (delegate* unmanaged<nint, uint, uint, uint, nint, int>)&OnKey, self, 0, 0);
        Gtk.gtk_widget_add_controller(window, keys);

        Gtk.gtk_window_present(window);
        _ = Gtk.gtk_widget_grab_focus(prompt._entry);
        return prompt;
    }

    /// <summary>Answers Cancel and takes the window down (loop thread).</summary>
    public void Dismiss() => Finish(ok: false);

    /// <summary>
    /// A window whose accessible role is a dialog's (construct-only), so screen readers and AT-SPI see it as one; the role
    /// is found by its nick, never by a number. A plain window when GTK has no such role.
    /// </summary>
    private static unsafe nint DialogWindow()
    {
        var roles = GLib.g_type_class_ref(Gtk.gtk_accessible_role_get_type());
        var dialog = GLib.g_enum_get_value_by_nick(roles, "dialog");
        if (dialog is null)
        {
            return Gtk.gtk_window_new();
        }

        var name = Marshal.StringToCoTaskMemUTF8("accessible-role");
        var value = default(GValue);
        try
        {
            _ = GLib.g_value_init(&value, Gtk.gtk_accessible_role_get_type());
            GLib.g_value_set_enum(&value, dialog->Value);
            return GLib.g_object_new_with_properties(Gtk.gtk_window_get_type(), 1, &name, &value);
        }
        finally
        {
            GLib.g_value_unset(&value);
            Marshal.FreeCoTaskMem(name);
        }
    }

    /// <summary>A label from GTK's own translations, as its dialogs show it, or the English one.</summary>
    private static string GtkText(string text) => Marshal.PtrToStringUTF8(Gtk.g_dgettext("gtk40", text)) ?? text;

    private void Finish(bool ok)
    {
        if (_answered.Task.IsCompleted)
        {
            return;
        }

        var text = ok ? Marshal.PtrToStringUTF8(Gtk.gtk_editable_get_text(_entry)) ?? "" : null;
        _answered.TrySetResult(text);
        var window = _window;
        _window = 0;
        if (window != 0)
        {
            Gtk.gtk_window_destroy(window);
        }
    }

    private static void On(nint data, Action<PromptWindow> work)
    {
        try
        {
            if (GCHandle.FromIntPtr(data).Target is PromptWindow prompt)
            {
                work(prompt);
            }
        }
        catch (Exception exception)
        {
            // Nothing may unwind into GLib.
            Console.Error.WriteLine("spar fail: the prompt window's signal failed: " + exception.Message);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnOk(nint button, nint data) => On(data, prompt => prompt.Finish(ok: true));

    [UnmanagedCallersOnly]
    private static void OnCancel(nint button, nint data) => On(data, prompt => prompt.Finish(ok: false));

    /// <summary>The window is gone (answered, or destroyed with its parent): Cancel unless answered, and the handle freed.</summary>
    [UnmanagedCallersOnly]
    private static void OnDestroy(nint window, nint data) => On(data, prompt =>
    {
        prompt._window = 0;
        prompt._answered.TrySetResult(null);
        prompt._self.Free();
    });

    /// <summary><c>key-pressed</c>: Escape is Cancel (TRUE stops it).</summary>
    [UnmanagedCallersOnly]
    private static int OnKey(nint controller, uint keyval, uint keycode, uint state, nint data)
    {
        if (keyval != Gtk.KeyEscape)
        {
            return 0;
        }

        On(data, prompt => prompt.Finish(ok: false));
        return 1;
    }
}
