using Spar.Files;
using Spar.Runtime;

namespace Spar.Bridge;

/// <summary>
/// The host's commands that act through the app's services rather than the calling window alone, under the host
/// contract <c>spar</c>: the page's C# actions (<see cref="Actions.ActionCommands"/>) and its notifications
/// (<see cref="Notifications.NotificationCommands"/>).
/// </summary>
internal static class ServiceCommands
{
    public static bool Handles(string command) =>
        Actions.ActionCommands.Handles(command) || Notifications.NotificationCommands.Handles(command);

    public static ValueTask<SparOutcome> InvokeAsync(
        IServiceProvider services, HostWindow? window, string command, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken) =>
        Actions.ActionCommands.Handles(command)
            ? Actions.ActionCommands.InvokeAsync(services, window, payload, cancellationToken)
            : Notifications.NotificationCommands.InvokeAsync(services, command, payload, cancellationToken);
}
