using System.Runtime.InteropServices;

namespace Spar.Linux.Interop;

/// <summary>
/// GTK 4's popover menu and the GIO menu model and actions it shows, checked against the 4.14 headers of Ubuntu 24.04
/// (<c>gtkpopovermenu.h</c>, <c>gtkpopover.h</c>, <c>gmenu.h</c>, <c>gsimpleaction.h</c>, <c>gsimpleactiongroup.h</c>).
/// All on the loop thread.
/// </summary>
internal static unsafe partial class Gtk
{
    /// <summary><c>GTK_ALIGN_START</c>.</summary>
    public const int AlignStart = 1;

    /// <summary><c>GTK_POS_BOTTOM</c>: the popover opens below its point.</summary>
    public const int PositionBottom = 3;

    /// <summary>A new, empty <c>GMenu</c>, owned.</summary>
    [LibraryImport(Gio)]
    public static partial nint g_menu_new();

    /// <summary>A new menu item with a label and a detailed action (<c>"group.name"</c>), owned.</summary>
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint g_menu_item_new(string label, string? detailedAction);

    /// <summary>Sets an attribute; a floating <paramref name="value"/> is sunk.</summary>
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    public static partial void g_menu_item_set_attribute_value(nint item, string attribute, nint value);

    /// <summary>How many items the model has.</summary>
    [LibraryImport(Gio)]
    public static partial int g_menu_model_get_n_items(nint model);

    /// <summary>Appends a copy of the item's attributes and links; the caller keeps its reference.</summary>
    [LibraryImport(Gio)]
    public static partial void g_menu_append_item(nint menu, nint item);

    /// <summary>Appends a section, drawn with a separator before it; the menu takes its own reference.</summary>
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    public static partial void g_menu_append_section(nint menu, string? label, nint section);

    /// <summary>Appends a submenu; the menu takes its own reference.</summary>
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    public static partial void g_menu_append_submenu(nint menu, string label, nint submenu);

    /// <summary>A new action group, owned.</summary>
    [LibraryImport(Gio)]
    public static partial nint g_simple_action_group_new();

    /// <summary>A new action without a parameter, owned.</summary>
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint g_simple_action_new(string name, nint parameterType);

    /// <summary>A new action with a state, which a menu draws as a check mark when it is a boolean; owned.</summary>
    [LibraryImport(Gio, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint g_simple_action_new_stateful(string name, nint parameterType, nint state);

    [LibraryImport(Gio)]
    public static partial void g_simple_action_set_enabled(nint action, int enabled);

    /// <summary>Adds the action to the group, which takes its own reference.</summary>
    [LibraryImport(Gio)]
    public static partial void g_action_map_add_action(nint map, nint action);

    /// <summary>The action's name, owned by the action.</summary>
    [LibraryImport(Gio)]
    public static partial byte* g_action_get_name(nint action);

    /// <summary>A new floating boolean <c>GVariant</c>.</summary>
    [LibraryImport(Glib)]
    public static partial nint g_variant_new_boolean(int value);

    /// <summary>A new popover menu showing the model, which it references; a floating widget.</summary>
    [LibraryImport(Library)]
    public static partial nint gtk_popover_menu_new_from_model(nint model);

    [LibraryImport(Library)]
    public static partial void gtk_widget_set_parent(nint widget, nint parent);

    [LibraryImport(Library)]
    public static partial void gtk_widget_unparent(nint widget);

    [LibraryImport(Library)]
    public static partial nint gtk_widget_get_parent(nint widget);

    [LibraryImport(Library)]
    public static partial void gtk_widget_set_halign(nint widget, int align);

    /// <summary>Makes the group's actions reachable as <c>"name.action"</c> from the widget and its children; 0 removes it.</summary>
    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial void gtk_widget_insert_action_group(nint widget, string name, nint group);

    /// <summary>The rectangle, in the parent's coordinates, the popover points at.</summary>
    [LibraryImport(Library)]
    public static partial void gtk_popover_set_pointing_to(nint popover, GdkRectangle* rectangle);

    [LibraryImport(Library)]
    public static partial void gtk_popover_set_has_arrow(nint popover, int hasArrow);

    [LibraryImport(Library)]
    public static partial void gtk_popover_set_position(nint popover, int position);

    [LibraryImport(Library)]
    public static partial void gtk_popover_popup(nint popover);

    [LibraryImport(Library)]
    public static partial void gtk_popover_popdown(nint popover);

    /// <summary><c>GdkRectangle</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct GdkRectangle
    {
        public int X;
        public int Y;
        public int Width;
        public int Height;
    }
}
