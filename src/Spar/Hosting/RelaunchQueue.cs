using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Spar.Hosting;

/// <summary>
/// The relaunches handed to the running instance (decision "The relaunch handler"; <c>docs/app-model.md</c> 3.14), and
/// the links and files that open the app (3.24) and the clicks on its notifications (3.26), for every host: a relaunch
/// is acknowledged as soon as it is queued here and never replayed. The app's handlers run off the window's UI thread,
/// one launch at a time in arrival order, with the app's root services; launches that arrive before the services exist
/// wait for them, and links and files also wait for the main window's first ready page. The token the handlers get is
/// cancelled when the app stops.
/// </summary>
internal sealed class RelaunchQueue(
    Func<Relaunch, IServiceProvider, CancellationToken, ValueTask>? handler,
    ILogger logger,
    Func<OpenRequest, IServiceProvider, CancellationToken, ValueTask>? openHandler = null,
    IReadOnlyList<string>? schemes = null,
    Func<NotificationActivation, IServiceProvider, CancellationToken, ValueTask>? notificationHandler = null)
{
    private static readonly Action<ILogger, int, Exception?> Ignored = LoggerMessage.Define<int>(
        LogLevel.Information, new EventId(30, "RelaunchIgnored"), "A relaunch with {Count} arguments: the app has no relaunch handler");

    private static readonly Action<ILogger, Exception?> HandlerFailed = LoggerMessage.Define(
        LogLevel.Error, new EventId(31, "RelaunchHandlerFailed"), "The app's relaunch handler failed");

    private static readonly Action<ILogger, Exception?> OpenIgnored = LoggerMessage.Define(
        LogLevel.Information, new EventId(32, "OpenIgnored"), "A link or files opened the app: the app has no open handler");

    private static readonly Action<ILogger, Exception?> OpenHandlerFailed = LoggerMessage.Define(
        LogLevel.Error, new EventId(33, "OpenHandlerFailed"), "The app's open handler failed");

    private static readonly Action<ILogger, int, Exception?> OpenDropped = LoggerMessage.Define<int>(
        LogLevel.Warning,
        new EventId(34, "OpenDropped"),
        "{Count} links or files that opened the app were dropped: a link whose scheme the app does not declare, a file that does not exist, or arguments Spar's packages do not pass");

    private static readonly Action<ILogger, Exception?> NotificationIgnored = LoggerMessage.Define(
        LogLevel.Information, new EventId(60, "NotificationIgnored"), "A notification was clicked: the app has no notification handler");

    private static readonly Action<ILogger, Exception?> NotificationHandlerFailed = LoggerMessage.Define(
        LogLevel.Error, new EventId(61, "NotificationHandlerFailed"), "The app's notification handler failed");

    private readonly Channel<Launch> _launches = Channel.CreateUnbounded<Launch>(new UnboundedChannelOptions { SingleReader = true });
    private readonly TaskCompletionSource _pageReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _stopping = new();
    private readonly IReadOnlyList<string> _schemes = schemes ?? [];
    private Task _worker = Task.CompletedTask;

    /// <summary>
    /// Queues a later launch: the links and files of one with Spar's own arguments, the app's own arguments otherwise.
    /// False once the app is stopping, when the caller must not acknowledge it. <paramref name="handled"/>, for the test
    /// host, completes once its handler has run or it was dropped.
    /// </summary>
    public bool TryAdd(Relaunch relaunch, TaskCompletionSource? handled = null)
    {
        if (OpenArguments.Read(relaunch.Arguments, relaunch.WorkingDirectory, _schemes, isFirstLaunch: false) is not { } open)
        {
            return _launches.Writer.TryWrite(new Launch(relaunch, null, handled, null));
        }

        return AddOpen(open, handled);
    }

    /// <summary>The first launch's links and files, if its arguments are Spar's; the app's own arguments stay in <c>args</c>.</summary>
    public void AddFirstLaunch(IReadOnlyList<string> arguments, string workingDirectory)
    {
        if (OpenArguments.Read(arguments, workingDirectory, _schemes, isFirstLaunch: true) is { } open)
        {
            AddOpen(open, null);
        }
    }

    /// <summary>
    /// Queues a click on one of the app's notifications, which reaches the app once the main window's page is ready, as
    /// links and files do. False once the app is stopping. <paramref name="handled"/>, for the test host, completes once
    /// its handler has run.
    /// </summary>
    public bool AddNotification(NotificationActivation activation, TaskCompletionSource? handled = null) =>
        _launches.Writer.TryWrite(new Launch(null, null, handled, activation));

    /// <summary>The main window's page reported ready for the first time: links and files may reach the app.</summary>
    public void PageReady() => _pageReady.TrySetResult();

    /// <summary>Starts handling queued launches once the app's services exist.</summary>
    public void Start(IServiceProvider services) => _worker = Task.Run(() => HandleAllAsync(services));

    /// <summary>Stops admitting launches, cancels the handlers' token and waits for the one running, if any.</summary>
    public async Task StopAsync()
    {
        _launches.Writer.TryComplete();
        await _stopping.CancelAsync();
        try
        {
            await _worker;
        }
        finally
        {
            _stopping.Dispose();
        }
    }

    private bool AddOpen(OpenLaunch open, TaskCompletionSource? handled)
    {
        if (open.Ignored > 0)
        {
            OpenDropped(logger, open.Ignored, null);
        }

        if (open.Requests.Count == 0)
        {
            handled?.TrySetResult();
            return true;
        }

        var queued = true;
        for (var i = 0; i < open.Requests.Count; i++)
        {
            var last = i == open.Requests.Count - 1;
            queued &= _launches.Writer.TryWrite(new Launch(null, open.Requests[i], last ? handled : null, null));
        }

        return queued;
    }

    private async Task HandleAllAsync(IServiceProvider services)
    {
        var token = _stopping.Token;
        try
        {
            await foreach (var launch in _launches.Reader.ReadAllAsync(token))
            {
                try
                {
                    await HandleAsync(launch, services, token);
                }
                finally
                {
                    launch.Handled?.TrySetResult();
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The app is stopping: launches still queued were acknowledged and are dropped, never replayed.
        }
    }

    private async Task HandleAsync(Launch launch, IServiceProvider services, CancellationToken token)
    {
        if (launch.Open is { } open)
        {
            // Links and files reach the app once its page can show what they open.
            await _pageReady.Task.WaitAsync(token);
            await RunAsync(openHandler is null ? null : () => openHandler(open, services, token), OpenIgnored, OpenHandlerFailed, token);
            return;
        }

        if (launch.Notification is { } activation)
        {
            // A click waits for the page as links do, so a click that started the app finds it ready.
            await _pageReady.Task.WaitAsync(token);
            await RunAsync(
                notificationHandler is null ? null : () => notificationHandler(activation, services, token),
                NotificationIgnored,
                NotificationHandlerFailed,
                token);
            return;
        }

        var relaunch = launch.Relaunch!;
        if (handler is null)
        {
            Ignored(logger, relaunch.Arguments.Count, null);
            return;
        }

        await RunAsync(() => handler(relaunch, services, token), null, HandlerFailed, token);
    }

    private async Task RunAsync(
        Func<ValueTask>? run, Action<ILogger, Exception?>? ignored, Action<ILogger, Exception?> failed, CancellationToken token)
    {
        if (run is null)
        {
            ignored?.Invoke(logger, null);
            return;
        }

        try
        {
            await run();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // One failing launch never stops the next one, nor the app.
            failed(logger, exception);
        }
    }

    /// <summary>One queued launch: a relaunch with the app's own arguments, a link or files, or a notification's click.</summary>
    private sealed record Launch(Relaunch? Relaunch, OpenRequest? Open, TaskCompletionSource? Handled, NotificationActivation? Notification);
}
