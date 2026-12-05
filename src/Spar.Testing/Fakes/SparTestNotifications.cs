using Spar.Hosting;
using Spar.Notifications;

namespace Spar.Testing;

/// <summary>
/// The app's notifications under the test host (<c>app.Notifications</c>): none reaches the machine's notification
/// centre, so a test leaves no entry behind and shows nothing on the screen. It keeps what the app showed, as the user
/// would see it, and a test clicks one, or one of its buttons, as a person would.
/// </summary>
public sealed class SparTestNotifications : INativeNotifications
{
    private readonly Lock _gate = new();
    private readonly List<Notification> _shown = [];
    private readonly List<Notification> _current = [];
    private RelaunchQueue? _launches;
    private string? _unavailable;

    internal SparTestNotifications()
    {
    }

    /// <summary>Every notification the app showed, in order, also the ones replaced or removed since.</summary>
    public IReadOnlyList<Notification> Shown
    {
        get
        {
            lock (_gate)
            {
                return [.. _shown];
            }
        }
    }

    /// <summary>The ones a person would find now: shown, and not replaced or removed since, the newest last.</summary>
    public IReadOnlyList<Notification> Current
    {
        get
        {
            lock (_gate)
            {
                return [.. _current];
            }
        }
    }

    string? INativeNotifications.Unavailable => _unavailable;

    /// <summary>This run may show none, as a black-box run on the developer's machine: <c>ShowAsync</c> answers <c>NotAllowed</c> with <paramref name="reason"/>.</summary>
    public SparTestNotifications Unavailable(string reason)
    {
        ArgumentException.ThrowIfNullOrEmpty(reason);
        _unavailable = reason;
        return this;
    }

    /// <summary>
    /// A click on the current notification with this id (null for the newest one without an id), on its body or on
    /// the button with <paramref name="button"/>'s id: it reaches <c>spar.OnNotification</c>, and this returns once the
    /// handler has run. No window is shown or focused. A notification or a button a person could not see throws.
    /// </summary>
    public async Task ClickAsync(string? id, string? button = null, CancellationToken cancellationToken = default)
    {
        var launches = _launches ?? throw new InvalidOperationException("The app has not started.");
        Notification notification;
        lock (_gate)
        {
            notification = _current.LastOrDefault(candidate => candidate.Id == id)
                ?? throw new InvalidOperationException($"No notification {(id is null ? "without an id" : $"'{id}'")} is shown; shown now: {Describe(_current)}.");
        }

        if (button is not null && notification.Buttons.All(candidate => candidate.Id != button))
        {
            throw new InvalidOperationException($"The notification has no button '{button}'; it has {Describe(notification.Buttons)}.");
        }

        lock (_gate)
        {
            // A click takes the notification away, as the notification centre does.
            _current.Remove(notification);
        }

        var handled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!launches.AddNotification(new NotificationActivation(id, button, isFirstLaunch: false), handled))
        {
            throw new InvalidOperationException("The app is stopping and refused the click.");
        }

        await handled.Task.WaitAsync(cancellationToken);
    }

    Task<Result<NotificationError>> INativeNotifications.ShowAsync(Notification notification, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _shown.Add(notification);
            if (notification.Id is { } id)
            {
                _current.RemoveAll(candidate => candidate.Id == id);
            }

            _current.Add(notification);
        }

        return Task.FromResult<Result<NotificationError>>(Result.Success);
    }

    Task INativeNotifications.RemoveAsync(string id, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _current.RemoveAll(candidate => candidate.Id == id);
        }

        return Task.CompletedTask;
    }

    internal void Attach(RelaunchQueue? launches) => _launches = launches;

    private static string Describe(IEnumerable<Notification> notifications)
    {
        var names = notifications.Select(candidate => candidate.Id is null ? $"\"{candidate.Title}\" (no id)" : $"'{candidate.Id}'").ToList();
        return names.Count == 0 ? "none" : string.Join(", ", names);
    }

    private static string Describe(IEnumerable<NotificationButton> buttons)
    {
        var names = buttons.Select(candidate => $"'{candidate.Id}'").ToList();
        return names.Count == 0 ? "none" : string.Join(", ", names);
    }
}
