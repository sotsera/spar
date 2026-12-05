namespace Spar;

/// <summary>
/// Shows the app's notifications (<c>docs/app-model.md</c> 3.26): toasts in Windows' notification centre, the desktop's
/// notifications on Linux. Only an app that declares <c>spar.Notifications()</c> shows any. Injectable; the work never
/// runs on a window's UI thread. Under the test host nothing is shown: <c>app.Notifications</c> records them.
/// </summary>
public interface INotifications
{
    /// <summary>
    /// Shows a notification, replacing the shown one with the same <see cref="Notification.Id"/>. It fails only when
    /// the system refuses it: whether the user turned the app's notifications off, or a focus mode holds them back, is
    /// the system's to decide, and is not reported. A notification that breaks the rules on its fields throws
    /// <see cref="ArgumentException"/>.
    /// </summary>
    Task<Result<NotificationError>> ShowAsync(Notification notification, CancellationToken cancellationToken);

    /// <summary>Takes the notification with this id away from the screen and the notification centre; an unknown one changes nothing.</summary>
    Task RemoveAsync(string id, CancellationToken cancellationToken);
}
