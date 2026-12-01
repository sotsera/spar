using System.Runtime.InteropServices;

namespace Spar.Linux.Interop;

/// <summary>
/// GTK 4.14's asynchronous print dialog and the print settings and page setup it gives, checked against the headers of
/// Ubuntu 24.04 (<c>gtkprintdialog.h</c>, <c>print/gtkprintsettings.h</c>, <c>print/gtkpagesetup.h</c>,
/// <c>print/gtkpapersize.h</c>). All on the loop thread.
/// </summary>
internal static unsafe partial class Gtk
{
    /// <summary><c>GTK_PAGE_ORIENTATION_LANDSCAPE</c>; portrait is 0.</summary>
    public const int Landscape = 1;

    /// <summary><c>GTK_UNIT_MM</c>.</summary>
    public const int UnitMillimetres = 3;

    /// <summary>A new <c>GtkPrintDialog</c>, owned.</summary>
    [LibraryImport(Library)]
    public static partial nint gtk_print_dialog_new();

    [LibraryImport(Library)]
    public static partial void gtk_print_dialog_set_modal(nint dialog, int modal);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial void gtk_print_dialog_set_title(nint dialog, string title);

    /// <summary>Shows the dialog to choose a printer and its settings; the answer reaches the callback on the loop.</summary>
    [LibraryImport(Library)]
    public static partial void gtk_print_dialog_setup(nint dialog, nint parent, nint cancellable, delegate* unmanaged<nint, nint, nint, void> callback, nint data);

    /// <summary>The choice, owned (<c>gtk_print_setup_unref</c>), or 0 with <paramref name="error"/> set.</summary>
    [LibraryImport(Library)]
    public static partial nint gtk_print_dialog_setup_finish(nint dialog, nint result, nint* error);

    /// <summary>The choice's print settings, owned by the setup.</summary>
    [LibraryImport(Library)]
    public static partial nint gtk_print_setup_get_print_settings(nint setup);

    /// <summary>The choice's page setup, owned by the setup.</summary>
    [LibraryImport(Library)]
    public static partial nint gtk_print_setup_get_page_setup(nint setup);

    [LibraryImport(Library)]
    public static partial void gtk_print_setup_unref(nint setup);

    /// <summary>New print settings, owned.</summary>
    [LibraryImport(Library)]
    public static partial nint gtk_print_settings_new();

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial void gtk_print_settings_set(nint settings, string key, string? value);

    /// <summary>A new page setup, owned.</summary>
    [LibraryImport(Library)]
    public static partial nint gtk_page_setup_new();

    [LibraryImport(Library)]
    public static partial void gtk_page_setup_set_orientation(nint setup, int orientation);

    [LibraryImport(Library)]
    public static partial void gtk_page_setup_set_paper_size_and_default_margins(nint setup, nint size);

    [LibraryImport(Library)]
    public static partial void gtk_page_setup_set_top_margin(nint setup, double margin, int unit);

    [LibraryImport(Library)]
    public static partial void gtk_page_setup_set_bottom_margin(nint setup, double margin, int unit);

    [LibraryImport(Library)]
    public static partial void gtk_page_setup_set_left_margin(nint setup, double margin, int unit);

    [LibraryImport(Library)]
    public static partial void gtk_page_setup_set_right_margin(nint setup, double margin, int unit);

    /// <summary>A paper size by its PWG name (<c>iso_a4</c>, <c>na_letter</c>), owned (<c>gtk_paper_size_free</c>).</summary>
    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint gtk_paper_size_new(string name);

    [LibraryImport(Library)]
    public static partial void gtk_paper_size_free(nint size);
}

/// <summary>
/// WebKit's print operation and the view's print backgrounds setting, checked against WebKitGTK 6.0's
/// <c>WebKitPrintOperation.h</c> and <c>WebKitSettings.h</c>. All on the loop thread.
/// </summary>
internal static unsafe partial class WebKit
{
    /// <summary>A new print operation of the view, owned.</summary>
    [LibraryImport(Library)]
    public static partial nint webkit_print_operation_new(nint view);

    [LibraryImport(Library)]
    public static partial void webkit_print_operation_set_print_settings(nint operation, nint settings);

    [LibraryImport(Library)]
    public static partial void webkit_print_operation_set_page_setup(nint operation, nint setup);

    /// <summary>Prints with the operation's settings, without a dialog; <c>failed</c>, then <c>finished</c>, report it.</summary>
    [LibraryImport(Library)]
    public static partial void webkit_print_operation_print(nint operation);

    [LibraryImport(Library)]
    public static partial int webkit_settings_get_print_backgrounds(nint settings);

    [LibraryImport(Library)]
    public static partial void webkit_settings_set_print_backgrounds(nint settings, int print);
}
