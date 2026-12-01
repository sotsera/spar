namespace Spar;

/// <summary>
/// A power or session event of the machine (docs/app-model.md 3.11), as <see cref="ISystemEvents.Watch"/> yields it.
/// The page gets the same events through <c>system.on</c>.
/// </summary>
public closed record SystemEvent
{
    /// <summary>
    /// The machine starts to sleep or hibernate. Nothing waits for the app: Windows gives about 2 s, and on Linux Spar
    /// holds the sleep only until the event has been handed to every watcher and page.
    /// </summary>
    public sealed record Suspending : SystemEvent;

    /// <summary>The machine woke up.</summary>
    public sealed record Resumed : SystemEvent;

    /// <summary>The user's session was locked.</summary>
    public sealed record Locked : SystemEvent;

    /// <summary>The user's session was unlocked.</summary>
    public sealed record Unlocked : SystemEvent;

    /// <summary>
    /// The user signs out or the machine shuts down. It cannot be cancelled: the app's windows close by
    /// <paramref name="Deadline"/>, and the services are disposed after them.
    /// </summary>
    public sealed record SessionEnding(DateTimeOffset Deadline) : SystemEvent;
}

/// <summary>
/// The machine's power and session events (docs/app-model.md 3.11); inject it. One source per app: on Windows the
/// app's hidden top-level window, on Linux logind. Under the test host nothing comes from the machine; a test raises
/// events with <c>app.SystemEvents.Raise(…)</c>.
/// </summary>
public interface ISystemEvents
{
    /// <summary>
    /// The events from now on, until <paramref name="cancellationToken"/> is cancelled. Each watcher gets every event
    /// in order; one that falls 64 events behind loses the oldest.
    /// </summary>
    IAsyncEnumerable<SystemEvent> Watch(CancellationToken cancellationToken);
}

/// <summary>Keeps the machine awake during long work (docs/app-model.md 3.11); inject it.</summary>
public interface IPower
{
    /// <summary>
    /// Stops the machine from sleeping when it is idle until the result is disposed. A sleep the user asks for still
    /// happens, and the display may still turn off. <paramref name="reason"/> is shown by the system's tools, such as
    /// <c>powercfg /requests</c> on Windows. On Windows a power request; on Linux the desktop portal's inhibitor, or
    /// logind's idle inhibitor where there is no portal. Under the test host a fake records it (<c>app.Power.Holds</c>).
    /// </summary>
    IDisposable KeepAwake(string reason);
}
