using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;

namespace Spar.Machine;

/// <summary>
/// The app's <see cref="ISystemEvents"/> (decision "M3f's decide-first questions", item 6): one per app, fed by the
/// host's source (the hidden top-level window on Windows, logind on Linux), by the session-end close, and under the test
/// host by the test. <see cref="Raise"/> hands an event to every watcher and to every page's bridge (the event
/// <c>system</c>), and returns: nothing waits for a handler.
/// </summary>
internal sealed class SystemEventHub(TimeProvider time) : ISystemEvents
{
    /// <summary>The page's event, with <c>{"event": name}</c>.</summary>
    public const string PageEventName = "system";

    /// <summary>The events a watcher may fall behind by before it loses the oldest.</summary>
    private const int WatcherCapacity = 64;

    private readonly Lock _gate = new();
    private ChannelWriter<SystemEvent>[] _watchers = [];
    private Action<SystemEvent>[] _listeners = [];
    private int _sessionEnding;

    public async IAsyncEnumerable<SystemEvent> Watch([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var options = new BoundedChannelOptions(WatcherCapacity) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true };
        var channel = Channel.CreateBounded<SystemEvent>(options);
        Update(ref _watchers, channel.Writer, add: true);
        try
        {
            await foreach (var systemEvent in channel.Reader.ReadAllAsync(cancellationToken))
            {
                yield return systemEvent;
            }
        }
        finally
        {
            Update(ref _watchers, channel.Writer, add: false);
        }
    }

    /// <summary>
    /// Hands <paramref name="systemEvent"/> to every watcher and page, from any thread; returns once it is queued for
    /// each. A second <see cref="SystemEvent.SessionEnding"/> is dropped: the session ends once per app.
    /// </summary>
    public void Raise(SystemEvent systemEvent)
    {
        ArgumentNullException.ThrowIfNull(systemEvent);
        if (systemEvent is SystemEvent.SessionEnding && Interlocked.Exchange(ref _sessionEnding, 1) == 1)
        {
            return;
        }

        foreach (var watcher in Volatile.Read(ref _watchers))
        {
            _ = watcher.TryWrite(systemEvent);
        }

        foreach (var listener in Volatile.Read(ref _listeners))
        {
            listener(systemEvent);
        }
    }

    /// <summary>The session-end close started, with <paramref name="left"/> of its budget: <see cref="SystemEvent.SessionEnding"/>.</summary>
    public void SessionEnding(TimeSpan left) => Raise(new SystemEvent.SessionEnding(time.GetUtcNow() + left));

    /// <summary>
    /// Calls <paramref name="listener"/> with each event, on the raising thread: a page's bridge, which only posts it to
    /// its UI thread. Disposing the result stops the calls.
    /// </summary>
    public IDisposable Listen(Action<SystemEvent> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        Update(ref _listeners, listener, add: true);
        return new Listening(this, listener);
    }

    /// <summary>The page's name of an event: <c>suspending</c>, <c>resumed</c>, <c>locked</c>, <c>unlocked</c>, <c>sessionEnding</c>.</summary>
    public static string PageName(SystemEvent systemEvent) => systemEvent switch
    {
        SystemEvent.Suspending => "suspending",
        SystemEvent.Resumed => "resumed",
        SystemEvent.Locked => "locked",
        SystemEvent.Unlocked => "unlocked",
        SystemEvent.SessionEnding => "sessionEnding",
    };

    /// <summary>The page event's payload, <c>{"event":"locked"}</c>.</summary>
    public static ReadOnlyMemory<byte> PagePayload(SystemEvent systemEvent) =>
        Encoding.UTF8.GetBytes("{\"event\":\"" + PageName(systemEvent) + "\"}");

    private void Update<T>(ref T[] items, T item, bool add)
        where T : class
    {
        lock (_gate)
        {
            var next = add ? [.. items, item] : items.Where(existing => !ReferenceEquals(existing, item)).ToArray();
            Volatile.Write(ref items, next);
        }
    }

    private sealed class Listening(SystemEventHub hub, Action<SystemEvent> listener) : IDisposable
    {
        public void Dispose() => hub.Update(ref hub._listeners, listener, add: false);
    }
}
