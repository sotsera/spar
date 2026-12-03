using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Spar.Files;
using Spar.Runtime;

namespace Spar.Actions;

/// <summary>
/// The page's <c>runAction</c>, <c>{"id":"…"}</c>, under the host contract <c>spar</c>: runs a C# action, from its
/// shortcut or a menu, and answers once it ended. An id the app does not declare is <c>rejected</c> /
/// <c>invalid-request</c> (the generated <c>backendActions</c> keeps it from compiling); a window with an allow-list
/// runs only the actions its list names (<c>AllowActions</c>), else <c>forbidden-command</c>; the action's exception
/// is <c>failed</c>, logged by the bridge with the call.
/// </summary>
internal static class ActionCommands
{
    public const string Run = "runAction";

    public static bool Handles(string command) => command == Run;

    public static async ValueTask<SparOutcome> InvokeAsync(IServiceProvider services, HostWindow? window, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        if (!TryRead(payload, out var id))
        {
            return SparOutcome.FromFailure(SparFailure.InvalidRequest("runAction takes {\"id\":\"…\"}, an action's id."));
        }

        var actions = services.GetService<SparActions>();
        if (actions is null || !actions.TryGet(id, out var action))
        {
            return SparOutcome.FromFailure(SparFailure.InvalidRequest($"The app declares no C# action '{id}'."));
        }

        if (window?.Access is { } access && !access.AllowsAction(id))
        {
            return SparOutcome.FromFailure(SparFailure.ForbiddenAction(access.Window, id));
        }

        try
        {
            await SparActions.RunAsync(action, services, cancellationToken);
            return SparOutcome.FromValue(ReadOnlyMemory<byte>.Empty);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return SparOutcome.FromFailure(SparFailure.Cancelled());
        }
        catch (Exception exception)
        {
            return SparOutcome.FromFailure(SparFailure.Failed(exception));
        }
    }

    private static bool TryRead(ReadOnlyMemory<byte> payload, out string id)
    {
        id = "";
        try
        {
            using var document = JsonDocument.Parse(payload);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("id", out var value)
                || value.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            id = value.GetString()!;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
