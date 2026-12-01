using System.Runtime.InteropServices;
using Spar.Hosting;
using Spar.Windows.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Spar.Windows.SystemServices;

/// <summary>
/// The app's power and session events on Windows (decision "M3f's decide-first questions", item 6, and "M3f: the
/// system-services spike's proposals", item 4): a hidden top-level window of the UI thread, never shown (a message-only
/// window gets no broadcasts), registered for suspend and resume (<c>RegisterSuspendResumeNotification</c>) and for its
/// session's changes (<c>WTSRegisterSessionNotification</c>). Each event goes to the app's hub, which only queues it,
/// and to the log. Everything here runs on the UI thread.
/// </summary>
internal sealed class SystemEventWindow : IWindowMessages, IReportsErrors
{
    /// <summary>The hidden window's title, which a black-box test finds it by.</summary>
    public const string Title = "Spar system events";

    private readonly HostLog _log;
    private readonly Func<Machine.SystemEventHub?> _hub;
    private HWND _window;
    private nint _suspendResume;
    private bool _sessions;

    /// <summary>False from a suspend until the first resume message after it, so one wake raises one event.</summary>
    private bool _awake = true;

    private SystemEventWindow(HostLog log, Func<Machine.SystemEventHub?> hub)
    {
        _log = log;
        _hub = hub;
    }

    /// <summary>
    /// The window and its registrations (UI thread). <paramref name="hub"/> gives the app's hub once its services exist;
    /// an event before that has nobody to hear it and is only logged.
    /// </summary>
    public static unsafe SystemEventWindow Create(UiThread ui, HostLog log, Func<Machine.SystemEventHub?> hub)
    {
        var source = new SystemEventWindow(log, hub);
        source._window = ui.CreateWindow(Title, WINDOW_STYLE.WS_OVERLAPPED, null, source, WINDOW_EX_STYLE.WS_EX_TOOLWINDOW);
        var window = (nint)source._window.Value;

        source._suspendResume = SystemNotifications.RegisterSuspendResumeNotification(window, SystemNotifications.DeviceNotifyWindowHandle);
        var suspendError = source._suspendResume == 0 ? Marshal.GetLastPInvokeError() : 0;
        source._sessions = SystemNotifications.WTSRegisterSessionNotification(window, SystemNotifications.NotifyForThisSession);
        var sessionError = source._sessions ? 0 : Marshal.GetLastPInvokeError();

        var suspend = source._suspendResume != 0 ? "sleep and wake" : $"no sleep and wake (error {suspendError})";
        var sessions = source._sessions ? "lock and unlock" : $"no lock and unlock (error {sessionError})";
        log.Step($"system events: {suspend}, {sessions}");
        return source;
    }

    public LRESULT? OnMessage(HWND window, uint message, WPARAM wParam, LPARAM lParam)
    {
        if (message == SystemNotifications.PowerBroadcast)
        {
            OnPower((uint)wParam.Value);
            return new LRESULT(1);
        }

        if (message == SystemNotifications.SessionChange)
        {
            OnSession((uint)wParam.Value);
            return new LRESULT(0);
        }

        if (message == PInvoke.WM_NCDESTROY)
        {
            _window = HWND.Null;
        }

        return null;
    }

    public void Report(Exception exception) => _log.Error("The system events' window failed", exception);

    /// <summary>The registrations ended and the window destroyed (UI thread), before the loop ends.</summary>
    public unsafe void Destroy()
    {
        if (_window.IsNull)
        {
            return;
        }

        if (_sessions)
        {
            _ = SystemNotifications.WTSUnRegisterSessionNotification((nint)_window.Value);
            _sessions = false;
        }

        if (_suspendResume != 0)
        {
            _ = SystemNotifications.UnregisterSuspendResumeNotification(_suspendResume);
            _suspendResume = 0;
        }

        _ = PInvoke.DestroyWindow(_window);
    }

    private void OnPower(uint kind)
    {
        if (kind == SystemNotifications.ApmSuspend && _awake)
        {
            _awake = false;
            Raise(new SystemEvent.Suspending());
            return;
        }

        if (kind is SystemNotifications.ApmResumeAutomatic or SystemNotifications.ApmResumeSuspend && !_awake)
        {
            _awake = true;
            Raise(new SystemEvent.Resumed());
        }
    }

    private void OnSession(uint change)
    {
        if (change == SystemNotifications.SessionLock)
        {
            Raise(new SystemEvent.Locked());
        }
        else if (change == SystemNotifications.SessionUnlock)
        {
            Raise(new SystemEvent.Unlocked());
        }
    }

    private void Raise(SystemEvent systemEvent)
    {
        _log.Info($"System event: {Machine.SystemEventHub.PageName(systemEvent)}.");
        _hub()?.Raise(systemEvent);
    }
}
