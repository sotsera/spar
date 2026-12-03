using Spar.Linux.Interop;

namespace Spar.Linux;

/// <summary>
/// Close to tray (<c>docs/app-model.md</c> 3.5; decision "M3e's decide-first questions", item 8): the main window of an
/// app that declares <c>CloseToTray()</c> hides on the window manager's close, its page kept as it was, and the tray's
/// <see cref="TrayAction.ShowWindow"/> presents it again (<see cref="Focus"/>). Without a tray on the desktop (no
/// StatusNotifierItem watcher) it minimizes, so it stays reachable. Quit, the app's own close and the session's end
/// (<c>SIGTERM</c>, <c>SIGINT</c>) close it.
/// </summary>
internal sealed partial class AppWindow
{
    /// <summary>Whether the window is hidden, as close to tray leaves it (loop thread).</summary>
    public bool IsHidden => _window != 0 && Gtk.gtk_widget_get_visible(_window) == 0;

    /// <summary>Hides or minimizes the window for the user's close, when it closes to the tray (loop thread); false otherwise.</summary>
    private bool HidesToTray()
    {
        if (_opened is not null || !Options.HidesToTray || !Controllable || _tray is not { } tray)
        {
            return false;
        }

        if (tray.IsAvailable)
        {
            Gtk.gtk_widget_set_visible(_window, 0);
            _log.Step("closed to the tray: the window is hidden");
        }
        else
        {
            Gtk.gtk_window_minimize(_window);
            _log.Step("closed to the tray, which the desktop does not have: the window is minimized");
        }

        return true;
    }
}
