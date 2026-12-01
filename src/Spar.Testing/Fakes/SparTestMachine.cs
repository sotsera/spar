using Spar.Machine;

namespace Spar.Testing;

/// <summary>
/// Keeping the machine awake under the test host (<c>app.Power</c>): no request reaches the system, so a test never
/// changes how the machine it runs on sleeps. Each hold <see cref="IPower.KeepAwake"/> takes is recorded, and
/// <see cref="Holds"/> lists those not disposed yet.
/// </summary>
public sealed class SparTestPower : INativePower
{
    private readonly Lock _gate = new();
    private readonly List<Hold> _held = [];
    private readonly List<string> _taken = [];

    internal SparTestPower()
    {
    }

    /// <summary>The reasons of the holds not disposed yet, oldest first.</summary>
    public IReadOnlyList<string> Holds
    {
        get
        {
            lock (_gate)
            {
                return [.. _held.Select(hold => hold.Reason)];
            }
        }
    }

    /// <summary>The reasons of every hold taken so far, disposed or not, in order.</summary>
    public IReadOnlyList<string> Taken
    {
        get
        {
            lock (_gate)
            {
                return [.. _taken];
            }
        }
    }

    IDisposable INativePower.Hold(string reason)
    {
        var hold = new Hold(this, reason);
        lock (_gate)
        {
            _held.Add(hold);
            _taken.Add(reason);
        }

        return hold;
    }

    private void Release(Hold hold)
    {
        lock (_gate)
        {
            _ = _held.Remove(hold);
        }
    }

    private sealed class Hold(SparTestPower power, string reason) : IDisposable
    {
        public string Reason { get; } = reason;

        public void Dispose() => power.Release(this);
    }
}

/// <summary>
/// The machine's power and session events under the test host (<c>app.SystemEvents</c>): none comes from the machine;
/// <see cref="Raise"/> sends one to the app's <see cref="ISystemEvents"/> watchers and to its pages' <c>system.on</c>
/// handlers, as the host's source would. A session end the test starts (a close with <c>CloseReason.SessionEnd</c>)
/// raises <see cref="SystemEvent.SessionEnding"/> itself.
/// </summary>
public sealed class SparTestSystemEvents
{
    private readonly SystemEventHub _hub;

    internal SparTestSystemEvents(SystemEventHub hub) => _hub = hub;

    /// <summary>
    /// Raises <paramref name="systemEvent"/>, such as <c>new SystemEvent.Suspending()</c>; returns once every watcher
    /// and page has it queued. A second <see cref="SystemEvent.SessionEnding"/> is dropped, as the host drops it.
    /// </summary>
    public void Raise(SystemEvent systemEvent) => _hub.Raise(systemEvent);
}

/// <summary>
/// The network status under the test host (<c>app.Network</c>): the machine's network is never read, so a test sees
/// the status it sets, available and not metered until then. A change reaches <see cref="INetworkStatus.Watch"/> about a
/// second later, as the host's monitor's does; with a fake <see cref="TimeProvider"/> (<c>o.Time(…)</c>), when the test
/// advances it.
/// </summary>
public sealed class SparTestNetwork
{
    private readonly SparNetworkStatus _status;

    internal SparTestNetwork(SparNetworkStatus status) => _status = status;

    /// <summary>The status the app reads now.</summary>
    public NetworkStatus Current => _status.Current;

    /// <summary>Sets the status, as the OS's monitor would report it.</summary>
    public void Set(bool isAvailable, bool isMetered = false) => _status.Report(new NetworkStatus(isAvailable, isMetered));
}
