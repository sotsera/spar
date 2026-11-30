using Microsoft.Extensions.DependencyInjection;
using Windows.Win32;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Spar.Windows;

/// <summary>
/// Close to tray (<c>docs/app-model.md</c> 3.5; decision "M3e's decide-first questions", item 8): the main window of an
/// app that declares <c>CloseToTray()</c> hides on the user's close, its page kept as it was, and the tray's
/// <see cref="TrayAction.ShowWindow"/> shows it again (<see cref="Focus"/>). Without a tray on the desktop it minimizes,
/// so it stays reachable. Quit, the app's own close, Ctrl+C and the session's end close it.
/// </summary>
internal sealed partial class AppWindow
{
    /// <summary>Whether the window is hidden, as close to tray leaves it (UI thread).</summary>
    public bool IsHidden => !_window.IsNull && !PInvoke.IsWindowVisible(_window);

    /// <summary>Hides or minimizes the window for the user's close, when it closes to the tray (UI thread); false otherwise.</summary>
    private bool HidesToTray()
    {
        if (_opened is not null || !Options.HidesToTray || !Controllable || _running is not { } running)
        {
            return false;
        }

        var tray = running.Services.GetService<ITray>();
        if (tray?.IsAvailable == true)
        {
            PInvoke.ShowWindow(_window, SHOW_WINDOW_CMD.SW_HIDE);
            _log.Step("closed to the tray: the window is hidden");
        }
        else
        {
            PInvoke.ShowWindow(_window, _offscreen ? SHOW_WINDOW_CMD.SW_SHOWMINNOACTIVE : SHOW_WINDOW_CMD.SW_MINIMIZE);
            _log.Step("closed to the tray, which the desktop does not have: the window is minimized");
        }

        return true;
    }
}
