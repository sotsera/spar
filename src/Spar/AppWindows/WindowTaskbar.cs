using System.Globalization;
using Spar.Runtime;

namespace Spar.AppWindows;

/// <summary>What a window's taskbar progress shows.</summary>
internal enum TaskbarProgressKind
{
    None,
    Normal,
    Indeterminate,
    Paused,
    Error,
}

/// <summary>
/// A window's taskbar state as its host shows it, and shows again after the taskbar button is made again (an Explorer
/// restart loses both progress and overlay: decision "M3f: the system-services spike's proposals", item 6).
/// </summary>
internal sealed record TaskbarState(TaskbarProgressKind Progress, double Value, int? Count, ReadOnlyMemory<byte> Icon, string? Description)
{
    /// <summary>No progress and no badge.</summary>
    public static TaskbarState Empty => new(TaskbarProgressKind.None, 0, null, default, null);

    /// <summary>Whether a badge shows: a count above 0, or the app's own icon.</summary>
    public bool HasBadge => Count is > 0 || !Icon.IsEmpty;

    /// <summary>The state in a log line: <c>progress 40 %, badge 3</c>.</summary>
    public string Describe()
    {
        var progress = Progress switch
        {
            TaskbarProgressKind.None => "no progress",
            TaskbarProgressKind.Normal => string.Create(CultureInfo.InvariantCulture, $"progress {Value * 100:0} %"),
            TaskbarProgressKind.Indeterminate => "progress indeterminate",
            TaskbarProgressKind.Paused => string.Create(CultureInfo.InvariantCulture, $"progress paused at {Value * 100:0} %"),
            TaskbarProgressKind.Error => string.Create(CultureInfo.InvariantCulture, $"progress failed at {Value * 100:0} %"),
            _ => "progress " + Progress,
        };
        var badge = Count is { } count ? $"badge {count}" : !Icon.IsEmpty ? $"badge icon ({Description})" : "no badge";
        return progress + ", " + badge;
    }
}

/// <summary>
/// Where a window's taskbar state goes: the host's window (its taskbar button, the launcher entry), or under the test
/// host the fake that records it.
/// </summary>
internal interface ITaskbarSink
{
    /// <summary>Whether the state can show there (<see cref="ITaskbar.IsAvailable"/>).</summary>
    bool TaskbarAvailable { get; }

    /// <summary>The state changed: the sink reads <see cref="WindowTaskbar.State"/> when it applies it (any thread).</summary>
    void TaskbarChanged(WindowTaskbar taskbar);
}

/// <summary>
/// One window's <see cref="ITaskbar"/>: the state, kept so its host can show it again, and the sink it goes to, read at
/// each call (a window not made yet or gone has none, and keeps its state).
/// </summary>
internal sealed class WindowTaskbar(string windowId, Func<ITaskbarSink?> sink) : ITaskbar
{
    /// <summary>The largest PNG an app's own badge may be: a 32 px icon needs far less.</summary>
    public const int MaxIconBytes = 1024 * 1024;

    private readonly Lock _gate = new();
    private TaskbarState _state = TaskbarState.Empty;

    /// <summary>The window's id (<c>main</c>, <c>settings-1</c>).</summary>
    public string WindowId { get; } = windowId;

    public TaskbarState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    public bool IsAvailable => sink()?.TaskbarAvailable ?? false;

    public void SetProgress(double value)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "The progress is a share from 0 to 1.");
        }

        var clamped = Math.Clamp(value, 0, 1);
        Update(state => state with { Progress = TaskbarProgressKind.Normal, Value = clamped });
    }

    public void SetProgressState(TaskbarProgress state)
    {
        var kind = state switch
        {
            TaskbarProgress.Indeterminate => TaskbarProgressKind.Indeterminate,
            TaskbarProgress.Paused => TaskbarProgressKind.Paused,
            TaskbarProgress.Error => TaskbarProgressKind.Error,
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Not a TaskbarProgress value."),
        };
        Update(current => current with { Progress = kind });
    }

    public void ClearProgress() => Update(state => state with { Progress = TaskbarProgressKind.None, Value = 0 });

    public void SetBadge(int? count)
    {
        if (count < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count), count, "A badge counts from 1; null or 0 clears it.");
        }

        var shown = count is > 0 ? count : null;
        Update(state => state with { Count = shown, Icon = default, Description = null });
    }

    public void SetBadge(ReadOnlyMemory<byte> png, string description)
    {
        if (png.IsEmpty || png.Length > MaxIconBytes)
        {
            throw new ArgumentException($"The badge is a PNG of 1 to {MaxIconBytes} bytes.", nameof(png));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        var copy = png.ToArray();
        Update(state => state with { Count = null, Icon = copy, Description = description });
    }

    /// <summary>Sends the state to the sink again: a window that just got its control, or its button made again.</summary>
    public void Reapply()
    {
        if (State != TaskbarState.Empty)
        {
            sink()?.TaskbarChanged(this);
        }
    }

    private void Update(Func<TaskbarState, TaskbarState> change)
    {
        lock (_gate)
        {
            var next = change(_state);
            if (next == _state)
            {
                return;
            }

            _state = next;
        }

        sink()?.TaskbarChanged(this);
    }
}

/// <summary>
/// The services' <see cref="ITaskbar"/> (decision "M3f's decide-first questions", item 3): the calling window's in a
/// command's scope, the main window's elsewhere; with no window, the test host's fake when there is one, otherwise
/// nothing shows and it is unavailable.
/// </summary>
internal sealed class SparTaskbar(SparCall call, IWindows windows, ITaskbarRecorder? recorder) : ITaskbar
{
    private ITaskbar Target => (call.Window ?? Main()) is AppWindowHandle handle ? handle.Taskbar : recorder?.Windowless ?? Detached;

    private static WindowTaskbar Detached => new(WindowRoutes.Main, static () => null);

    public bool IsAvailable => Target.IsAvailable;

    public void SetProgress(double value) => Target.SetProgress(value);

    public void SetProgressState(TaskbarProgress state) => Target.SetProgressState(state);

    public void ClearProgress() => Target.ClearProgress();

    public void SetBadge(int? count) => Target.SetBadge(count);

    public void SetBadge(ReadOnlyMemory<byte> png, string description) => Target.SetBadge(png, description);

    private IAppWindow? Main()
    {
        try
        {
            return windows.Main;
        }
        catch (InvalidOperationException)
        {
            // No window here: a test without the Window surface, or a host that opens none.
            return null;
        }
    }
}

/// <summary>The test host's fake taskbar, which every window's state goes to instead of its host's.</summary>
internal interface ITaskbarRecorder : ITaskbarSink
{
    /// <summary>The taskbar of a call with no window (a test without the Window surface): the main window's, kept.</summary>
    WindowTaskbar Windowless { get; }
}
