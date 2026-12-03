using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace Spar.Machine;

/// <summary>
/// The app's <see cref="INetworkStatus"/> (decision "M3f's decide-first questions", item 7, and "M3f: the
/// system-services spike's proposals", item 3): the status the host's monitor last reported (<see cref="Report"/>), and
/// each watcher's changes about a second after a report. Until a monitor reports, the network is available and not
/// metered, which is also what a host without a monitor (the loopback host) keeps.
/// </summary>
internal sealed class SparNetworkStatus : INetworkStatus
{
    /// <summary>How long a watch waits after a report before it reads the status.</summary>
    public const int DebounceMilliseconds = 1_000;

    private readonly TimeProvider _time;
    private readonly TimeSpan _debounce;
    private readonly Lock _gate = new();
    private NetworkStatus _current = new(IsAvailable: true, IsMetered: false);
    private Action[] _reported = [];

    public SparNetworkStatus(TimeProvider time)
        : this(time, TimeSpan.FromMilliseconds(DebounceMilliseconds))
    {
    }

    /// <summary>A shorter <paramref name="debounce"/> is for Spar's own tests.</summary>
    internal SparNetworkStatus(TimeProvider time, TimeSpan debounce)
    {
        _time = time;
        _debounce = debounce;
    }

    public NetworkStatus Current => Volatile.Read(ref _current);

    /// <summary>The monitor's status now, from any thread; the watchers read it after their wait.</summary>
    public void Report(NetworkStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        Volatile.Write(ref _current, status);
        foreach (var reported in Volatile.Read(ref _reported))
        {
            reported();
        }
    }

    public async IAsyncEnumerable<NetworkStatus> Watch([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // One pending report is enough: whatever comes during the wait is read with the status after it.
        var reports = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
        Action reported = () => reports.Writer.TryWrite(true);
        Update(reported, add: true);
        try
        {
            var last = Current;
            while (await reports.Reader.WaitToReadAsync(cancellationToken))
            {
                _ = reports.Reader.TryRead(out _);
                await Task.Delay(_debounce, _time, cancellationToken);
                _ = reports.Reader.TryRead(out _);

                var now = Current;
                if (now != last)
                {
                    last = now;
                    yield return now;
                }
            }
        }
        finally
        {
            Update(reported, add: false);
        }
    }

    private void Update(Action reported, bool add)
    {
        lock (_gate)
        {
            var next = add ? [.. _reported, reported] : _reported.Where(existing => !ReferenceEquals(existing, reported)).ToArray();
            Volatile.Write(ref _reported, next);
        }
    }
}
