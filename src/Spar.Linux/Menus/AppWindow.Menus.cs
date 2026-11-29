using System.Runtime.InteropServices;
using Spar.AppWindows;
using Spar.Linux.Interop;

namespace Spar.Linux;

/// <summary>
/// The window's native context menus as <see cref="IContextMenus"/> (decision "The menus and tray design, from the
/// menus-tray spike", item 5): a <c>GtkPopoverMenu</c> over a menu model, with an action per item in a group of the
/// menu's own, opened below the page's point with no arrow and its start at the point, as a context menu opens. The
/// menu keeps GTK's own behaviour: keys skip a disabled item, and the click that closes the menu outside it does not
/// reach the page. Separators become sections, which GTK draws with a line between them. A disabled submenu is shown as
/// a disabled item: GTK greys a submenu only through an action of its own.
/// </summary>
internal sealed partial class AppWindow : IContextMenus
{
    private const string MenuGroup = "spar-menu";

    /// <summary>The open menu (loop thread): one at a time, a second request answering nothing at once.</summary>
    private OpenMenu? _menu;

    Task<string?> IContextMenus.ShowAsync(double x, double y, IReadOnlyList<MenuItem> items, CancellationToken cancellationToken)
    {
        if (_ui is not { } ui)
        {
            return Task.FromResult<string?>(null);
        }

        var shown = new OpenMenu(this);
        ui.Post(
            () =>
            {
                try
                {
                    ShowMenu(shown, x, y, items, cancellationToken);
                }
                catch (Exception exception)
                {
                    shown.Answer.TrySetException(exception);
                }
            },
            "menu");
        return shown.Answer.Task;
    }

    /// <summary>Builds the menu and pops it up (loop thread); <see cref="OnMenuClosed"/> answers.</summary>
    private unsafe void ShowMenu(OpenMenu shown, double x, double y, IReadOnlyList<MenuItem> items, CancellationToken cancellationToken)
    {
        if (_menu is not null || !Controllable || _view is not { } view || cancellationToken.IsCancellationRequested)
        {
            shown.Answer.TrySetResult(null);
            return;
        }

        shown.Handle = GCHandle.Alloc(shown);
        var self = GCHandle.ToIntPtr(shown.Handle);
        var group = Gtk.g_simple_action_group_new();
        var model = BuildMenu(items, group, shown.Ids, self);
        Gtk.gtk_widget_insert_action_group(view.Handle, MenuGroup, group);
        GLib.g_object_unref(group);

        var popover = Gtk.gtk_popover_menu_new_from_model(model);
        GLib.g_object_unref(model);
        Gtk.gtk_widget_set_parent(popover, view.Handle);
        shown.Popover = GLib.g_object_ref(popover);

        // The view's pixels are CSS pixels at the page's zoom; GTK scales them for the display itself.
        var zoom = ZoomNow;
        var point = new Gtk.GdkRectangle { X = (int)Math.Round(x * zoom), Y = (int)Math.Round(y * zoom), Width = 1, Height = 1 };
        Gtk.gtk_popover_set_pointing_to(popover, &point);
        Gtk.gtk_popover_set_has_arrow(popover, 0);
        Gtk.gtk_popover_set_position(popover, Gtk.PositionBottom);
        Gtk.gtk_widget_set_halign(popover, Gtk.AlignStart);
        _ = GLib.g_signal_connect_data(popover, "closed", (delegate* unmanaged<nint, nint, void>)&OnMenuClosed, self, 0, 0);

        _menu = shown;
        shown.Ending = cancellationToken.Register(() => _ui?.Post(() => EndMenu(shown), "menu end"));
        Gtk.gtk_popover_popup(popover);
    }

    /// <summary>Closes the menu, if it is still open (loop thread).</summary>
    private void EndMenu(OpenMenu shown)
    {
        if (_menu == shown && shown.Popover != 0)
        {
            Gtk.gtk_popover_popdown(shown.Popover);

            // A popover whose view went with its window may never say "closed".
            _ui?.Post(() => FinishMenu(shown), "menu ended");
        }
    }

    /// <summary>
    /// A menu model with the items: an action <c>item-N</c> for each command, N its place in <paramref name="ids"/>,
    /// stateful for a checked item, disabled for a disabled one; separators split the items into sections.
    /// </summary>
    private static nint BuildMenu(IReadOnlyList<MenuItem> items, nint group, List<string> ids, nint self)
    {
        var menu = Gtk.g_menu_new();
        var section = Gtk.g_menu_new();
        foreach (var item in items)
        {
            if (item.IsSeparator)
            {
                section = EndSection(menu, section);
                continue;
            }

            if (item is { Items: { } children, Enabled: true })
            {
                var submenu = BuildMenu(children, group, ids, self);
                Gtk.g_menu_append_submenu(section, Label(item), submenu);
                GLib.g_object_unref(submenu);
                continue;
            }

            var name = $"item-{ids.Count}";
            ids.Add(item.Items is null ? item.Id : "");
            AddAction(group, name, item, self);
            var entry = Gtk.g_menu_item_new(Label(item), $"{MenuGroup}.{name}");
            if (GtkAccelerator.From(item.Shortcut) is { } accelerator)
            {
                Gtk.g_menu_item_set_attribute_value(entry, "accel", GLib.g_variant_new_string(accelerator));
            }

            Gtk.g_menu_append_item(section, entry);
            GLib.g_object_unref(entry);
        }

        _ = EndSection(menu, section);
        return menu;
    }

    /// <summary>Appends the section when it has items, and starts the next.</summary>
    private static nint EndSection(nint menu, nint section)
    {
        if (Gtk.g_menu_model_get_n_items(section) > 0)
        {
            Gtk.g_menu_append_section(menu, null, section);
        }

        GLib.g_object_unref(section);
        return Gtk.g_menu_new();
    }

    private static unsafe void AddAction(nint group, string name, MenuItem item, nint self)
    {
        var action = item.Checked
            ? Gtk.g_simple_action_new_stateful(name, 0, Gtk.g_variant_new_boolean(1))
            : Gtk.g_simple_action_new(name, 0);
        if (!item.Enabled || item.Items is not null)
        {
            Gtk.g_simple_action_set_enabled(action, 0);
        }

        // Connected, the handler replaces the default one, which would toggle a checked item's state.
        _ = GLib.g_signal_connect_data(action, "activate", (delegate* unmanaged<nint, nint, nint, void>)&OnMenuItem, self, 0, 0);
        Gtk.g_action_map_add_action(group, action);
        GLib.g_object_unref(action);
    }

    /// <summary>The label with its underscores doubled: a popover menu reads a single one as the access key.</summary>
    private static string Label(MenuItem item) => item.Label.Replace("_", "__", StringComparison.Ordinal);

    [UnmanagedCallersOnly]
    private static unsafe void OnMenuItem(nint action, nint parameter, nint data)
    {
        if (GCHandle.FromIntPtr(data).Target is not OpenMenu shown)
        {
            return;
        }

        var name = Marshal.PtrToStringUTF8((nint)Gtk.g_action_get_name(action)) ?? "";
        if (name.StartsWith("item-", StringComparison.Ordinal) && int.TryParse(name.AsSpan(5), out var index) && index < shown.Ids.Count)
        {
            shown.Chosen = shown.Ids[index];
        }
    }

    /// <summary>
    /// The popover closed: answered in a posted call, since GTK may activate the chosen item's action after "closed",
    /// and still uses the popover while the signal runs.
    /// </summary>
    [UnmanagedCallersOnly]
    private static void OnMenuClosed(nint popover, nint data)
    {
        if (GCHandle.FromIntPtr(data).Target is OpenMenu shown)
        {
            shown.Window._ui?.Post(() => shown.Window.FinishMenu(shown), "menu closed");
        }
    }

    /// <summary>Answers the page and lets the popover go (loop thread); its view may be gone with its window.</summary>
    private void FinishMenu(OpenMenu shown)
    {
        if (shown.Popover == 0)
        {
            return;
        }

        var popover = shown.Popover;
        shown.Popover = 0;
        var view = Gtk.gtk_widget_get_parent(popover);
        if (view != 0)
        {
            Gtk.gtk_widget_unparent(popover);
            Gtk.gtk_widget_insert_action_group(view, MenuGroup, 0);
        }

        GLib.g_object_unref(popover);
        if (_menu == shown)
        {
            _menu = null;
        }

        shown.Ending.Dispose();
        shown.Answer.TrySetResult(shown.Chosen is { Length: > 0 } chosen ? chosen : null);
        shown.Handle.Free();
    }

    /// <summary>One shown menu: its answer, its items' ids by action, the item chosen, and its popover while open.</summary>
    private sealed class OpenMenu
    {
        public OpenMenu(AppWindow window)
        {
            Window = window;
        }

        public AppWindow Window { get; }

        /// <summary>The handle the menu's signals carry, from its popup until it is answered.</summary>
        public GCHandle Handle { get; set; }

        public TaskCompletionSource<string?> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<string> Ids { get; } = [];

        public string? Chosen { get; set; }

        /// <summary>A reference of the menu's own to its popover, until it is answered (loop thread); 0 after.</summary>
        public nint Popover { get; set; }

        public CancellationTokenRegistration Ending { get; set; }
    }
}
