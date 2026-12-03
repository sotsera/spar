using Spar.AppWindows;
using Windows.Win32;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Spar.Windows;

/// <summary>
/// Capture protection (decision "2026-11-14, Screen-capture protection"; <c>docs/app-model.md</c> 6.7):
/// <c>SetWindowDisplayAffinity</c> with <c>WDA_EXCLUDEFROMCAPTURE</c>, which leaves the window out of screenshots,
/// recordings and screen sharing from Windows 10 2004 (build 19041). Earlier builds only have <c>WDA_MONITOR</c>, which
/// shows the window black instead, so there protection is not available. A kind with <c>ProtectFromCapture()</c> gets
/// it before its window is shown; the page hears each change as the event <c>capture</c>.
/// </summary>
internal sealed partial class AppWindow
{
    private readonly CaptureState _capture = new(OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041));

    Task<bool> IWindowControl.SetCaptureProtectionAsync(bool protect)
    {
        if (_ui is not { } ui)
        {
            return Task.FromResult(false);
        }

        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(
            () =>
            {
                var took = Controllable && ApplyCaptureProtection(protect);
                SendToPage(CaptureCommands.Event, _capture.Payload());
                done.TrySetResult(took);
            },
            "capture protection");
        return done.Task;
    }

    /// <summary>The new window's protection, before it is shown, for a kind with <c>ProtectFromCapture()</c> (UI thread).</summary>
    private void StartCaptureProtection()
    {
        if (Options.CaptureProtected)
        {
            _ = ApplyCaptureProtection(protect: true);
        }
    }

    /// <summary>Whether the OS leaves the window out of capture now, as its display affinity says (UI thread; window tests).</summary>
    internal bool CaptureExcluded
    {
        get
        {
            return !_window.IsNull
                && PInvoke.GetWindowDisplayAffinity(_window, out var affinity)
                && affinity == (uint)WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE;
        }
    }

    /// <summary>Sets or lifts the exclusion (UI thread); true once the window is as asked.</summary>
    private bool ApplyCaptureProtection(bool protect)
    {
        if (!_capture.Available)
        {
            _log.Info("Capture protection is not available: it needs Windows 10 2004 or later.");
            return false;
        }

        var affinity = protect ? WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE : WINDOW_DISPLAY_AFFINITY.WDA_NONE;
        if (!PInvoke.SetWindowDisplayAffinity(_window, affinity))
        {
            _log.Warn($"SetWindowDisplayAffinity failed with error {System.Runtime.InteropServices.Marshal.GetLastPInvokeError()}.");
            return false;
        }

        _capture.Protected = protect;
        return true;
    }
}
