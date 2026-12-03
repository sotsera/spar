namespace Spar;

/// <summary>
/// Whether the machine has a network, and whether it is metered. Available is not reachable: a server the app needs may
/// still be out of reach, and a failed call is the real signal.
/// </summary>
public sealed record NetworkStatus(bool IsAvailable, bool IsMetered);

/// <summary>
/// The machine's network status (docs/app-model.md 3.12); inject it. It follows each OS's own monitor: Windows'
/// connectivity hint, GIO's network monitor on Linux (the one WebKitGTK follows). The page uses the web's own
/// <c>navigator.onLine</c> and its <c>online</c> and <c>offline</c> events instead. Under the test host the status is
/// the test's (<c>app.Network.Set(…)</c>), available and not metered until it says otherwise.
/// </summary>
public interface INetworkStatus
{
    /// <summary>The status now.</summary>
    NetworkStatus Current { get; }

    /// <summary>
    /// Each change from now on, until <paramref name="cancellationToken"/> is cancelled: about a second after the
    /// monitor reports one, and only when the status then differs from the last one yielded (or from
    /// <see cref="Current"/> when the watch started).
    /// </summary>
    IAsyncEnumerable<NetworkStatus> Watch(CancellationToken cancellationToken);
}
