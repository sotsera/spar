namespace Spar;

/// <summary>
/// A notification the app shows (<c>docs/app-model.md</c> 3.26): a title, an optional body, the app's name and icon,
/// which the system adds, and up to three buttons. A click on it, or on a button, reaches <c>spar.OnNotification</c>.
/// </summary>
/// <param name="Title">The first line, at most 256 characters, with no line breaks.</param>
/// <param name="Body">The text under it, at most 1,024 characters; line breaks are kept.</param>
public sealed record Notification(string Title, string? Body = null)
{
    /// <summary>
    /// The app's own name for it: a later notification with the same id replaces it, <c>RemoveAsync</c> takes it away,
    /// and a click reports it. Letters, digits, <c>.</c>, <c>_</c> and <c>-</c>, at most 64 characters; null for none.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>Up to three buttons, in the order shown, each with an id of its own.</summary>
    public IReadOnlyList<NotificationButton> Buttons { get; init; } = [];
}

/// <summary>A button on a notification.</summary>
/// <param name="Id">What a click on it reports: letters, digits, <c>.</c>, <c>_</c> and <c>-</c>, at most 64 characters.</param>
/// <param name="Label">Its text, at most 64 characters, with no line breaks.</param>
public sealed record NotificationButton(string Id, string Label);

/// <summary>
/// A click on one of the app's notifications (<c>docs/app-model.md</c> 3.26), on its body or on a button, also when the
/// click started the app. Any program of the same user can make one up, so it names what to show, never what to allow.
/// </summary>
public sealed record NotificationActivation
{
    internal NotificationActivation(string? id, string? button, bool isFirstLaunch)
    {
        Id = id;
        Button = button;
        IsFirstLaunch = isFirstLaunch;
    }

    /// <summary>The notification's <see cref="Notification.Id"/>; null when it had none.</summary>
    public string? Id { get; }

    /// <summary>The button's <see cref="NotificationButton.Id"/>; null for a click on the notification itself.</summary>
    public string? Button { get; }

    /// <summary>Whether the click started the app, rather than reaching it running.</summary>
    public bool IsFirstLaunch { get; }
}

/// <summary>Why a notification was not shown.</summary>
public closed record NotificationError
{
    /// <summary>The app does not declare <c>spar.Notifications()</c>, or this run may not show any (the reason says which).</summary>
    public sealed record NotAllowed(string Reason) : NotificationError;

    /// <summary>The system refused it, or this host shows none (a page in a browser during development).</summary>
    public sealed record Failed(string Reason) : NotificationError;
}
