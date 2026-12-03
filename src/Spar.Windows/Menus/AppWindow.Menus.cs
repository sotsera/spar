using Spar.AppWindows;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Spar.Windows;

/// <summary>
/// The window's native context menus as <see cref="IContextMenus"/> (decision "The menus and tray design, from the
/// menus-tray spike", item 4): a popup menu from <c>TrackPopupMenuEx</c>, opened from a posted call once the page's
/// own event has returned, at the page's point turned into screen pixels. The focus moves to the window itself first,
/// away from the browser's child window, which is in another process: with the focus there, the menu was slower to
/// show. The menu keeps Windows' own behaviour: a disabled item is highlighted but cannot be chosen, and the click
/// that closes the menu outside it reaches the page.
/// </summary>
internal sealed partial class AppWindow : IContextMenus
{
    /// <summary>Whether a menu is open (UI thread): one at a time, a second request answering nothing at once.</summary>
    private bool _menuOpen;

    /// <summary>While set (UI thread), <c>WM_SETFOCUS</c> keeps the focus on the window instead of moving it into the page.</summary>
    private bool _menuTakesFocus;

    Task<string?> IContextMenus.ShowAsync(double x, double y, IReadOnlyList<MenuItem> items, CancellationToken cancellationToken)
    {
        if (_ui is not { } ui)
        {
            return Task.FromResult<string?>(null);
        }

        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(
            () =>
            {
                try
                {
                    done.TrySetResult(ShowMenu(x, y, items, cancellationToken));
                }
                catch (Exception exception)
                {
                    done.TrySetException(exception);
                }
            },
            "menu");
        return done.Task;
    }

    /// <summary>Shows the menu and waits in its modal loop, which keeps pumping the thread's messages (UI thread).</summary>
    private unsafe string? ShowMenu(double x, double y, IReadOnlyList<MenuItem> items, CancellationToken cancellationToken)
    {
        if (_menuOpen || !Controllable || _view is null || cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        var ids = new List<string>();
        var menu = BuildMenu(items, ids);
        var screen = ScreenPoint(x, y);
        _menuOpen = true;
        try
        {
            // The page's call ends the menu when it is cancelled: the page went away, or the window is closing.
            using var ending = cancellationToken.Register(() => _ui?.Post(EndMenu, "menu end"));

            _menuTakesFocus = true;
            _ = PInvoke.SetFocus(_window);
            _menuTakesFocus = false;

            var flags = TRACK_POPUP_MENU_FLAGS.TPM_RETURNCMD | TRACK_POPUP_MENU_FLAGS.TPM_RIGHTBUTTON;
            var chosen = (int)PInvoke.TrackPopupMenuEx(menu, (uint)flags, screen.X, screen.Y, _window, null);
            return chosen > 0 && chosen <= ids.Count ? ids[chosen - 1] : null;
        }
        finally
        {
            _menuOpen = false;
            _menuTakesFocus = false;
            _ = PInvoke.DestroyMenu(menu);
            if (Controllable)
            {
                _view?.WindowState.OnSetFocus();
            }
        }
    }

    /// <summary>Ends the open menu, if this window's is (UI thread).</summary>
    private void EndMenu()
    {
        if (_menuOpen)
        {
            _ = PInvoke.EndMenu();
        }
    }

    /// <summary>The page's point in CSS pixels as a screen point: the view fills the client area from its origin.</summary>
    private System.Drawing.Point ScreenPoint(double x, double y)
    {
        var scale = PageFrame.Scale(_window, _view?.ZoomFactor ?? 1);
        var point = new System.Drawing.Point((int)Math.Round(x * scale), (int)Math.Round(y * scale));
        _ = PInvoke.ClientToScreen(_window, ref point);
        return point;
    }

    /// <summary>
    /// A popup menu with the items, each command numbered by its place in <paramref name="ids"/> plus one (0 is the
    /// answer for nothing chosen). Destroying the menu destroys its submenus.
    /// </summary>
    internal static unsafe HMENU BuildMenu(IReadOnlyList<MenuItem> items, List<string> ids)
    {
        var menu = PInvoke.CreatePopupMenu();
        foreach (var item in items)
        {
            if (item.IsSeparator)
            {
                Append(menu, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, null);
                continue;
            }

            var state = item.Enabled ? 0 : MENU_ITEM_FLAGS.MF_GRAYED;
            if (item.Items is { } children)
            {
                var submenu = BuildMenu(children, ids);
                Append(menu, MENU_ITEM_FLAGS.MF_POPUP | state, (nuint)submenu.Value, Text(item));
                continue;
            }

            ids.Add(item.Id);
            var mark = item.Checked ? MENU_ITEM_FLAGS.MF_CHECKED : 0;
            Append(menu, MENU_ITEM_FLAGS.MF_STRING | state | mark, (nuint)ids.Count, Text(item));
        }

        return menu;
    }

    private static unsafe void Append(HMENU menu, MENU_ITEM_FLAGS flags, nuint id, string? text)
    {
        fixed (char* chars = text)
        {
            _ = PInvoke.AppendMenu(menu, flags, id, chars);
        }
    }

    /// <summary>
    /// The item's text: an ampersand doubled, since a single one marks the access key, a tab turned into a space, since
    /// the tab separates the label from the shortcut, which Windows draws right-aligned.
    /// </summary>
    private static string Text(MenuItem item)
    {
        var label = item.Label.Replace("&", "&&", StringComparison.Ordinal).Replace('\t', ' ');
        return item.Shortcut is { Length: > 0 } shortcut ? label + "\t" + shortcut.Replace('\t', ' ') : label;
    }
}
