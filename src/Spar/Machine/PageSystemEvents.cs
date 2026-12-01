namespace Spar.Machine;

/// <summary>
/// A bridge's share of the app's <see cref="SystemEventHub"/>: each event handed to <c>post</c>, which sends it to the
/// current document as the <c>system</c> event on the bridge's UI thread. A bridge made before the app's services
/// exist listens once they do; disposing stops it either way.
/// </summary>
internal sealed class PageSystemEvents : IDisposable
{
    private readonly Lock _gate = new();
    private IDisposable? _listening;
    private bool _disposed;

    private PageSystemEvents()
    {
    }

    /// <summary>Listens on the hub of <paramref name="services"/> now.</summary>
    public static PageSystemEvents Listen(IServiceProvider services, Action<SystemEvent> post)
    {
        var page = new PageSystemEvents();
        page.Start(services, post);
        return page;
    }

    /// <summary>Listens once <paramref name="app"/> is built; a build that fails is reported where it is awaited.</summary>
    public static PageSystemEvents Listen(Task<SparRunningApp> app, Action<SystemEvent> post)
    {
        var page = new PageSystemEvents();
        _ = app.ContinueWith(
            built => page.Start(built.Result.Services, post),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        return page;
    }

    public void Dispose()
    {
        IDisposable? listening;
        lock (_gate)
        {
            _disposed = true;
            listening = _listening;
            _listening = null;
        }

        listening?.Dispose();
    }

    private void Start(IServiceProvider services, Action<SystemEvent> post)
    {
        if (services.GetService(typeof(SystemEventHub)) is not SystemEventHub hub)
        {
            return;
        }

        var listening = hub.Listen(post);
        lock (_gate)
        {
            if (!_disposed)
            {
                _listening = listening;
                return;
            }
        }

        listening.Dispose();
    }
}
