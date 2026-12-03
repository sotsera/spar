namespace Spar;

/// <summary>A progress state besides a value (<see cref="ITaskbar.SetProgressState"/>).</summary>
public enum TaskbarProgress
{
    /// <summary>Work whose share done is not known: a moving bar.</summary>
    Indeterminate,

    /// <summary>The work is paused at its last value (yellow on Windows).</summary>
    Paused,

    /// <summary>The work failed at its last value (red on Windows).</summary>
    Error,
}

/// <summary>
/// Progress and a badge on a window's taskbar button (Windows) or the app's launcher entry (Linux), docs/app-model.md
/// 3.10; inject it. In a command it acts on the calling window, elsewhere on the main window, and
/// <see cref="IAppWindow.Taskbar"/> on a chosen one. It is decoration, not a result: where it is unsupported (no
/// taskbar button, no launcher showing the entry) the calls do nothing and <see cref="IsAvailable"/> is false. Under the
/// test host a fake records the calls (<c>app.Taskbar</c>).
/// </summary>
public interface ITaskbar
{
    /// <summary>
    /// Whether the progress and the badge can show: on Windows a window with a taskbar button; on Linux an installed
    /// desktop file named by the app id, whose launcher entry docks and panels that support it show.
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>The share done, from 0 to 1 (clamped), as a normal progress bar.</summary>
    void SetProgress(double value);

    /// <summary>
    /// Indeterminate, or paused or failed at the last value. A name of its own, so <c>SetProgress(0)</c> means 0 % (a
    /// literal 0 converts to any enum).
    /// </summary>
    void SetProgressState(TaskbarProgress state);

    /// <summary>No progress shown.</summary>
    void ClearProgress();

    /// <summary>
    /// A count, null or 0 to clear it: on Windows Spar draws it as a small overlay in the theme's accent colours, "9+"
    /// above 9 at the smallest size and "99+" above 99 at larger ones, and screen readers hear the count; on Linux the
    /// launcher shows it.
    /// </summary>
    void SetBadge(int? count);

    /// <summary>
    /// The app's own badge on Windows: a PNG, drawn at the overlay's size, and <paramref name="description"/> for screen
    /// readers. Linux launchers show counts only, so there it clears the badge.
    /// </summary>
    void SetBadge(ReadOnlyMemory<byte> png, string description);
}
