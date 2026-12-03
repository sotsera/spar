using Spar.AppWindows;

namespace Spar.Linux;

/// <summary>
/// Capture protection (decision "2026-11-14, Screen-capture protection"): neither X11 nor Wayland lets an app keep its
/// window out of screenshots, recordings or screen sharing, so it is never available here and every request answers
/// false. A kind with <c>ProtectFromCapture()</c> says so in the log once its window opens.
/// </summary>
internal sealed partial class AppWindow
{
    private readonly CaptureState _capture = new(available: false);

    Task<bool> IWindowControl.SetCaptureProtectionAsync(bool protect) => Task.FromResult(false);

    /// <summary>The note for a kind that asked for protection from its start.</summary>
    private void StartCaptureProtection()
    {
        if (Options.CaptureProtected)
        {
            _log.Info("Capture protection is not available on Linux: the window shows in screenshots and screen sharing.");
        }
    }
}
