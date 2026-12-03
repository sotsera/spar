namespace Spar;

/// <summary>Taskbar progress states besides a value.</summary>
public enum TaskbarProgress
{
    Indeterminate,
    Paused,
    Error,
}

/// <summary>Progress and a badge on the window's taskbar button (Windows) or launcher entry (Linux); injectable.
/// Where unsupported the calls do nothing and <see cref="IsAvailable"/> is false: it is decoration, not a result.</summary>
public interface ITaskbar
{
    bool IsAvailable { get; }

    /// <summary>A value from 0 to 1.</summary>
    void SetProgress(double value);

    void SetProgressState(TaskbarProgress state);

    void ClearProgress();

    /// <summary>A count, drawn as a small overlay on Windows and shown by the launcher on Linux; null clears it.</summary>
    void SetBadge(int? count);

    /// <summary>The app's own badge on Windows, a PNG with its description for screen readers.</summary>
    void SetBadge(ReadOnlyMemory<byte> png, string description);
}
