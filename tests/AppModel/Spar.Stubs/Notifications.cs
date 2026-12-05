namespace Spar;

/// <summary>A notification; the system adds the app's name and icon.</summary>
public sealed record Notification(string Title, string? Body = null)
{
    /// <summary>The app's own name for it: a later one with the same id replaces it, and a click reports it.</summary>
    public string? Id { get; init; }

    /// <summary>Up to three buttons, in the order shown.</summary>
    public IReadOnlyList<NotificationButton> Buttons { get; init; } = [];
}

/// <summary>A button on a notification: the id a click reports, and its text.</summary>
public sealed record NotificationButton(string Id, string Label);

/// <summary>A click on one of the app's notifications, on its body or one of its buttons.</summary>
public sealed record NotificationActivation
{
    internal NotificationActivation(string? id, string? button, bool isFirstLaunch)
    {
        Id = id;
        Button = button;
        IsFirstLaunch = isFirstLaunch;
    }

    /// <summary>The notification's id, or null when it had none.</summary>
    public string? Id { get; }

    /// <summary>The button's id, or null for a click on the body.</summary>
    public string? Button { get; }

    /// <summary>Whether this click started the app.</summary>
    public bool IsFirstLaunch { get; }
}

/// <summary>Why a notification was not shown.</summary>
public closed record NotificationError
{
    /// <summary>The app does not declare notifications, or this run may show none.</summary>
    public sealed record NotAllowed(string Reason) : NotificationError;

    /// <summary>The system refused it.</summary>
    public sealed record Failed(string Reason) : NotificationError;
}

/// <summary>The app's notifications; injectable.</summary>
public interface INotifications
{
    /// <summary>Shows a notification, replacing the shown one with the same id.</summary>
    Task<Result<NotificationError>> ShowAsync(Notification notification, CancellationToken cancellationToken);

    /// <summary>Takes the notification with this id away; an unknown id changes nothing.</summary>
    Task RemoveAsync(string id, CancellationToken cancellationToken);
}

public sealed partial class SparBuilder
{
    internal bool NotificationsDeclared { get; private set; }

    internal Func<NotificationActivation, IServiceProvider, CancellationToken, ValueTask>? NotificationHandler { get; private set; }

    /// <summary>Declares notifications; read by the build, for the packages.</summary>
    public SparBuilder Notifications()
    {
        NotificationsDeclared = true;
        return this;
    }

    /// <summary>Receives each click on one of the app's notifications.</summary>
    public SparBuilder OnNotification(Func<NotificationActivation, IServiceProvider, CancellationToken, ValueTask> handler)
    {
        NotificationHandler = handler;
        return this;
    }

    /// <summary>The notification handler when it finishes at once.</summary>
    public SparBuilder OnNotification(Action<NotificationActivation, IServiceProvider> handler) => OnNotification((click, services, _) =>
    {
        handler(click, services);
        return ValueTask.CompletedTask;
    });
}
