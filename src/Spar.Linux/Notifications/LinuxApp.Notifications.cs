using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Spar.Hosting;
using Spar.Linux.Notifications;
using Spar.Notifications;
using Spar.Registration;

namespace Spar.Linux;

/// <summary>
/// The app's notifications on Linux (<c>docs/app-model.md</c> 3.26): the notification server outside a Flatpak, the
/// portal inside one (<see cref="LinuxNotifications"/>). When <c>Program.cs</c> declares <c>spar.Notifications()</c>,
/// the clicks are listened for once the services exist; a click brings the main window forward with the token the
/// desktop gave it, then joins the launch queue, which hands it to <c>spar.OnNotification</c> once the page is ready.
/// </summary>
internal sealed partial class LinuxApp
{
    private LinuxNotifications? _notifications;

    /// <summary>The notifications, for the services: before Spar's fallbacks, so a test's or the app's own replacement wins.</summary>
    private void AddNotifications(IServiceCollection services)
    {
        _notifications = new LinuxNotifications(_identity, _title, Prerequisites.InFlatpak(File.Exists), _log);
        services.TryAddSingleton<INativeNotifications>(_notifications);
    }

    /// <summary>
    /// Once the services exist, on the thread pool: the click listener, with the app's name as people see it. Nothing
    /// when the app declares no notifications or a test replaced them.
    /// </summary>
    private void StartNotifications(SparRunningApp running)
    {
        if (!_app.Builder.NotificationsDeclared || _notifications is not { } notifications
            || !ReferenceEquals(running.Services.GetService<INativeNotifications>(), notifications))
        {
            return;
        }

        var name = running.Services.GetRequiredService<RegistrationSetup>().Name;
        var startedByActivation = _app.Builder.Args is [OpenArguments.DBusActivated, ..];
        _ = Task.Run(() =>
        {
            try
            {
                notifications.Start(name, OnNotificationClicked, OnActivated, startedByActivation);
            }
            catch (Exception exception)
            {
                _log.Warn($"Notifications' clicks will not reach the app: {exception.GetType().Name}: {exception.Message}");
            }
        });
    }

    /// <summary>A click, on the main loop: the main window comes forward, then the click joins the queue.</summary>
    private void OnNotificationClicked(NotificationActivation activation, string? activationToken)
    {
        OnActivated(activationToken);
        if (!_relaunches.AddNotification(activation))
        {
            _log.Warn("A notification's click arrived while the app was stopping and was dropped.");
        }
    }

    /// <summary>The portal's plain activation, or a click's first half: the main window comes forward.</summary>
    private void OnActivated(string? activationToken)
    {
        var ui = _ui;
        var window = _window;
        if (ui is null || window is null || window.IsClosing)
        {
            return;
        }

        ui.Post(
            () =>
            {
                if (!window.IsClosing)
                {
                    window.BringForward(0, activationToken);
                }
            },
            "notification");
    }

    /// <summary>At exit, after the services: the bus name first, so a later click starts a new process.</summary>
    private void StopNotifications() => _notifications?.Dispose();
}
