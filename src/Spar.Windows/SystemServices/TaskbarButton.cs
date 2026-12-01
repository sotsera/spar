using System.Globalization;
using Spar.AppWindows;
using Spar.Hosting;
using Spar.Windows.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Spar.Windows.SystemServices;

/// <summary>
/// One window's taskbar button (decision "M3f's decide-first questions", item 5, and "M3f: the system-services spike's
/// proposals", item 6): <c>ITaskbarList3</c>'s progress and overlay, applied once Explorer said the button exists
/// (<c>TaskbarButtonCreated</c>) and again each time it says so, since an Explorer restart loses both. Everything here
/// runs on the window's UI thread.
/// </summary>
internal sealed class TaskbarButton(HostLog log, string windowId)
{
    private ITaskbarList3? _list;
    private bool _created;
    private HICON _icon;
    private TaskbarState? _shown;

    /// <summary>Explorer made the window's button, at its start or after a restart: the state goes on it (again).</summary>
    public void Created(HWND window, TaskbarState state)
    {
        var again = _created;
        _created = true;
        _shown = null;
        if (_list is null && !CreateList())
        {
            return;
        }

        log.Step($"taskbar: window {windowId}'s button {(again ? "made again" : "made")}");

        // A new button shows nothing yet: only a state set before, or one an Explorer restart lost, goes on it.
        if (again || state != TaskbarState.Empty)
        {
            Apply(window, state);
        }
    }

    /// <summary>Shows <paramref name="state"/>, once the button exists; until then it waits for <see cref="Created"/>.</summary>
    public unsafe void Apply(HWND window, TaskbarState state)
    {
        if (!_created || _list is not { } list || state == _shown)
        {
            return;
        }

        var handle = (nint)window.Value;
        var flags = state.Progress switch
        {
            TaskbarProgressKind.Normal => TaskbarList.Normal,
            TaskbarProgressKind.Indeterminate => TaskbarList.Indeterminate,
            TaskbarProgressKind.Paused => TaskbarList.Paused,
            TaskbarProgressKind.Error => TaskbarList.Error,
            _ => TaskbarList.NoProgress,
        };
        var progress = list.SetProgressState(handle, flags);
        if (state.Progress is TaskbarProgressKind.Normal or TaskbarProgressKind.Paused or TaskbarProgressKind.Error)
        {
            progress = Worst(progress, list.SetProgressValue(handle, (ulong)Math.Round(state.Value * 1000), 1000));
        }

        var overlay = SetOverlay(list, window, state);
        _shown = state;
        var failed = progress < 0 || overlay < 0 ? string.Create(CultureInfo.InvariantCulture, $" (0x{Worst(progress, overlay):X8})") : "";
        log.Step($"taskbar: window {windowId}: {state.Describe()}{failed}");
    }

    /// <summary>The list and the last icon let go (UI thread), as the window is destroyed.</summary>
    public void Release()
    {
        Com.Release(_list);
        _list = null;
        DestroyIcon();
    }

    private unsafe bool CreateList()
    {
        var created = ShellNative.CoCreateInstance(TaskbarList.Class, 0, Shell.ClsctxInprocServer, TaskbarList.Iid, out var pointer);
        if (created < 0)
        {
            log.Warn(string.Create(CultureInfo.InvariantCulture, $"taskbar: the taskbar list could not be made (0x{created:X8}); no progress or badge."));
            return false;
        }

        var list = Com.Take<ITaskbarList3>(pointer);
        var initialised = list.HrInit();
        if (initialised < 0)
        {
            Com.Release(list);
            log.Warn(string.Create(CultureInfo.InvariantCulture, $"taskbar: the taskbar list did not start (0x{initialised:X8}); no progress or badge."));
            return false;
        }

        _list = list;
        return true;
    }

    /// <summary>The badge at the overlay's size for the window's DPI, or none; the previous icon destroyed once replaced.</summary>
    private unsafe int SetOverlay(ITaskbarList3 list, HWND window, TaskbarState state)
    {
        var previous = _icon;
        string? description = null;
        if (state.HasBadge)
        {
            var dpi = PInvoke.GetDpiForWindow(window);
            var size = PInvoke.GetSystemMetricsForDpi(SYSTEM_METRICS_INDEX.SM_CXSMICON, dpi == 0 ? 96u : dpi);
            if (state.Count is { } count)
            {
                _icon = BadgeIcon.Count(count, size, BadgeIcon.Accent());
                description = count.ToString(CultureInfo.CurrentCulture);
            }
            else
            {
                _icon = BadgeIcon.Png(state.Icon.Span, size);
                description = state.Description;
            }
        }
        else
        {
            _icon = HICON.Null;
        }

        var set = list.SetOverlayIcon((nint)window.Value, (nint)_icon.Value, description);
        if (!previous.IsNull)
        {
            PInvoke.DestroyIcon(previous);
        }

        return set;
    }

    private void DestroyIcon()
    {
        if (!_icon.IsNull)
        {
            PInvoke.DestroyIcon(_icon);
            _icon = HICON.Null;
        }
    }

    private static int Worst(int first, int second) => first < 0 ? first : second;
}
