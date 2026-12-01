using Spar.AppWindows;

namespace Spar.Testing;

/// <summary>What a window's taskbar shows under the test host (<see cref="SparTestTaskbar.Of"/>).</summary>
/// <param name="Progress">The share done from 0 to 1, or null with no progress or an indeterminate one.</param>
/// <param name="State">Indeterminate, paused or failed; null for a normal bar or none.</param>
/// <param name="Badge">The badge's count, or null.</param>
/// <param name="BadgeIcon">The description of the app's own badge, or null.</param>
public sealed record SparTestTaskbarState(double? Progress, TaskbarProgress? State, int? Badge, string? BadgeIcon);

/// <summary>
/// The taskbar under the test host (<c>app.Taskbar</c>): no taskbar button or launcher entry is touched, and each
/// window's progress and badge (<see cref="ITaskbar"/>, <see cref="IAppWindow.Taskbar"/>, the page's <c>taskbar</c>) is
/// kept here by window id. Available unless the test sets <see cref="IsAvailable"/>, so the app's code shows what it
/// would.
/// </summary>
public sealed class SparTestTaskbar : ITaskbarRecorder
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, TaskbarState> _windows = new(StringComparer.Ordinal);
    private readonly List<string> _changes = [];

    /// <summary>What <see cref="ITaskbar.IsAvailable"/> answers in this test; true by default.</summary>
    public bool IsAvailable { get; set; } = true;

    /// <summary>Each change in order, as <c>main: progress 40 %, badge 3</c>.</summary>
    public IReadOnlyList<string> Changes
    {
        get
        {
            lock (_gate)
            {
                return [.. _changes];
            }
        }
    }

    WindowTaskbar ITaskbarRecorder.Windowless => Windowless;

    bool ITaskbarSink.TaskbarAvailable => IsAvailable;

    private WindowTaskbar Windowless { get; }

    internal SparTestTaskbar() => Windowless = new WindowTaskbar(WindowRoutes.Main, () => this);

    /// <summary>What the window <paramref name="windowId"/> (<c>main</c> by default) shows now.</summary>
    public SparTestTaskbarState Of(string windowId = WindowRoutes.Main)
    {
        TaskbarState state;
        lock (_gate)
        {
            state = _windows.GetValueOrDefault(windowId) ?? TaskbarState.Empty;
        }

        TaskbarProgress? named = state.Progress switch
        {
            TaskbarProgressKind.Indeterminate => TaskbarProgress.Indeterminate,
            TaskbarProgressKind.Paused => TaskbarProgress.Paused,
            TaskbarProgressKind.Error => TaskbarProgress.Error,
            _ => null,
        };
        double? share = state.Progress is TaskbarProgressKind.None or TaskbarProgressKind.Indeterminate ? null : state.Value;
        return new SparTestTaskbarState(share, named, state.Count, state.Icon.IsEmpty ? null : state.Description);
    }

    void ITaskbarSink.TaskbarChanged(WindowTaskbar taskbar)
    {
        var state = taskbar.State;
        lock (_gate)
        {
            _windows[taskbar.WindowId] = state;
            _changes.Add($"{taskbar.WindowId}: {state.Describe()}");
        }
    }
}
