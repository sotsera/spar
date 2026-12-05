using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Spar;

/// <summary>The app's notifications (<c>docs/app-model.md</c> 3.26; decision "M4b's decide-first questions", item 5).</summary>
public sealed partial class SparBuilder
{
    /// <summary>Whether <c>Program.cs</c> declared <see cref="Notifications"/>.</summary>
    internal bool NotificationsDeclared { get; private set; }

    /// <summary>The app's <see cref="OnNotification(Func{NotificationActivation, IServiceProvider, CancellationToken, ValueTask})"/> handler, if any.</summary>
    internal Func<NotificationActivation, IServiceProvider, CancellationToken, ValueTask>? NotificationHandler { get; private set; }

    /// <summary>
    /// Lets the app show notifications, through <see cref="INotifications"/> and the page's <c>notifications</c>: none
    /// is shown without it, and the page's calls are refused. The packages register what a click needs, and the bare
    /// executable writes it for the current user when it starts. The build reads this call from <c>Program.cs</c>, so
    /// write it as a statement of its own directly in the configuration.
    /// </summary>
    public SparBuilder Notifications()
    {
        NotificationsDeclared = true;
        return this;
    }

    /// <summary>
    /// Receives each click on one of the app's notifications, on its body or a button: also when the click started the
    /// app, once the main window's page has called <c>ready()</c>, and otherwise after Spar has shown and focused the main
    /// window. It runs off the window's UI thread, one at a time with the relaunches, links and files, with the app's root
    /// services; the token is cancelled when the app stops.
    /// </summary>
    public SparBuilder OnNotification(Func<NotificationActivation, IServiceProvider, CancellationToken, ValueTask> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        NotificationHandler = handler;
        return this;
    }

    /// <summary>The notification handler when it finishes at once.</summary>
    public SparBuilder OnNotification(Action<NotificationActivation, IServiceProvider> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return OnNotification((activation, services, _) =>
        {
            handler(activation, services);
            return ValueTask.CompletedTask;
        });
    }

    /// <summary>The declaration, as a singleton the notifications read.</summary>
    internal void ResolveNotifications() =>
        Services.TryAddSingleton(new Spar.Notifications.NotificationsDeclaration(NotificationsDeclared));
}
