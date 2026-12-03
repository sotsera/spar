using Microsoft.Extensions.DependencyInjection;
using Spar.AppWindows;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace Spar.Windows;

/// <summary>
/// The window's taskbar progress and badge (docs/app-model.md 3.10): its handle's state goes to its
/// <see cref="SystemServices.TaskbarButton"/> on the UI thread, or under the test host to the fake. A test window
/// (offscreen, a tool window) and a modal (owned by its opener) have no taskbar button, so theirs is unavailable.
/// </summary>
internal sealed partial class AppWindow
{
    private SystemServices.TaskbarButton? _taskbarButton;
    private uint _taskbarButtonCreated;

    bool ITaskbarSink.TaskbarAvailable => TaskbarRecorder() is { } recorder
        ? recorder.TaskbarAvailable
        : !(SparTestSession.IsSupported && _offscreen) && _opened is not { IsModal: true };

    void ITaskbarSink.TaskbarChanged(WindowTaskbar taskbar)
    {
        if (TaskbarRecorder() is { } recorder)
        {
            recorder.TaskbarChanged(taskbar);
            return;
        }

        OnUi("taskbar", () => _taskbarButton?.Apply(_window, taskbar.State));
    }

    /// <summary>Listens for the button's creation (UI thread, as the window is made).</summary>
    private void StartTaskbar()
    {
        _taskbarButtonCreated = PInvoke.RegisterWindowMessage("TaskbarButtonCreated");
        _taskbarButton = new SystemServices.TaskbarButton(_log, Id);
    }

    /// <summary>The window's messages for the taskbar: <c>TaskbarButtonCreated</c> applies the state (again).</summary>
    private bool OnTaskbarMessage(uint message)
    {
        if (message != _taskbarButtonCreated || _taskbarButtonCreated == 0 || _taskbarButton is not { } button)
        {
            return false;
        }

        button.Created(_window, TaskbarHandle()?.WindowTaskbar.State ?? TaskbarState.Empty);
        return true;
    }

    /// <summary>The handle the app's code holds for this window, whose taskbar state this window shows.</summary>
    private AppWindowHandle? TaskbarHandle() => _opened?.Handle ?? _windows?.Main;

    /// <summary>The test host's fake, which takes every window's state instead of its button.</summary>
    private ITaskbarRecorder? TaskbarRecorder() =>
        SparTestSession.IsSupported ? _running?.Services.GetService<ITaskbarRecorder>() : null;
}
