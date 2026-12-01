using Spar.AppWindows;

namespace Spar.Linux;

/// <summary>
/// The window's taskbar progress and badge (docs/app-model.md 3.10): its handle's state goes to the app's launcher
/// entry (<see cref="SystemServices.LauncherEntry"/>), which every window shares, or under the test host to the fake.
/// </summary>
internal sealed partial class AppWindow
{
    private SystemServices.LauncherEntry? _launcher;
    private ITaskbarRecorder? _taskbarRecorder;

    bool ITaskbarSink.TaskbarAvailable => _taskbarRecorder?.TaskbarAvailable ?? _launcher?.IsAvailable ?? false;

    void ITaskbarSink.TaskbarChanged(WindowTaskbar taskbar)
    {
        if (_taskbarRecorder is { } recorder)
        {
            recorder.TaskbarChanged(taskbar);
            return;
        }

        _launcher?.Show(taskbar);
    }

    /// <summary>Once the services exist: where the taskbar state goes, and what was set before goes there now.</summary>
    private void ConnectTaskbar(IServiceProvider services)
    {
        _taskbarRecorder = SparTestSession.IsSupported ? services.GetService(typeof(ITaskbarRecorder)) as ITaskbarRecorder : null;
        _launcher = services.GetService(typeof(SystemServices.LauncherEntry)) as SystemServices.LauncherEntry;
        TaskbarHandle()?.WindowTaskbar.Reapply();
    }

    /// <summary>The handle the app's code holds for this window, whose taskbar state this window shows.</summary>
    private AppWindowHandle? TaskbarHandle() => _opened?.Handle ?? _windows?.Main;
}
