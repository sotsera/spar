using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Spar.Files;
using Spar.Runtime;

namespace Spar.Notifications;

/// <summary>
/// The page's <c>notifications</c> (<c>docs/app-model.md</c> 6.18), under the host contract <c>spar</c>, through the
/// app's <see cref="INotifications"/>:
/// <list type="bullet">
/// <item><c>showNotification</c>, <c>{"title":"…","body":"…","id":"…","buttons":[{"id":"…","label":"…"}]}</c>
/// (<c>body</c>, <c>id</c> and <c>buttons</c> optional);</item>
/// <item><c>removeNotification</c>, <c>{"id":"…"}</c>.</item>
/// </list>
/// The declared errors are <c>notAllowed</c> and <c>failed</c>, each with its <c>reason</c>: an app that does not declare
/// <c>spar.Notifications()</c> refuses the page's calls (plan section 3c, level 2). A request that is not this shape, or
/// breaks the fields' rules, is <c>rejected</c> / <c>invalid-request</c>.
/// </summary>
internal static class NotificationCommands
{
    public const string Show = "showNotification";
    public const string Remove = "removeNotification";

    public static bool Handles(string command) => command is Show or Remove;

    public static async ValueTask<SparOutcome> InvokeAsync(IServiceProvider services, string command, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        var notifications = services.GetRequiredService<INotifications>();
        if (command == Remove)
        {
            if (ReadId(payload) is not { } id)
            {
                return Invalid("removeNotification takes {\"id\":\"…\"}, a notification's id.");
            }

            await notifications.RemoveAsync(id, cancellationToken);
            return SparOutcome.FromValue(ReadOnlyMemory<byte>.Empty);
        }

        if (ReadNotification(payload) is not { } notification)
        {
            return Invalid("showNotification takes {\"title\":\"…\",\"body\":\"…\",\"id\":\"…\",\"buttons\":[{\"id\":\"…\",\"label\":\"…\"}]}.");
        }

        if (NotificationRules.Problem(notification) is { } problem)
        {
            return Invalid(problem);
        }

        var shown = await notifications.ShowAsync(notification, cancellationToken);
        return shown.IsSuccess ? SparOutcome.FromValue(ReadOnlyMemory<byte>.Empty) : Error(shown.Error);
    }

    /// <summary>The page's notification, or null when the request is not the documented shape.</summary>
    internal static Notification? ReadNotification(ReadOnlyMemory<byte> payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 4 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryString(root, "title", required: true, out var title)
                || !TryString(root, "body", required: false, out var body)
                || !TryString(root, "id", required: false, out var id)
                || ReadButtons(root) is not { } buttons)
            {
                return null;
            }

            return new Notification(title!, body) { Id = id, Buttons = buttons };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static List<NotificationButton>? ReadButtons(JsonElement root)
    {
        if (!root.TryGetProperty("buttons"u8, out var list) || list.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > NotificationRules.MaxButtons)
        {
            return null;
        }

        var buttons = new List<NotificationButton>();
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || !TryString(item, "id", required: true, out var id)
                || !TryString(item, "label", required: true, out var label))
            {
                return null;
            }

            buttons.Add(new NotificationButton(id!, label!));
        }

        return buttons;
    }

    private static bool TryString(JsonElement element, string name, bool required, out string? value)
    {
        value = null;
        if (!element.TryGetProperty(name, out var property) || property.ValueKind == JsonValueKind.Null)
        {
            return !required;
        }

        if (property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = property.GetString();
        return true;
    }

    private static string? ReadId(ReadOnlyMemory<byte> payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 2 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !TryString(root, "id", required: true, out var id))
            {
                return null;
            }

            return NotificationRules.IdProblem(id!, "The id") is null ? id : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static SparOutcome Invalid(string problem) => SparOutcome.FromFailure(SparFailure.InvalidRequest(problem));

    private static SparOutcome Error(NotificationError error) => SparOutcome.FromError(FileRequest.Json(writer =>
    {
        writer.WriteStartObject();
        switch (error)
        {
            case NotificationError.NotAllowed refused:
                writer.WriteString("code", "notAllowed");
                writer.WriteString("reason", refused.Reason);
                break;
            case NotificationError.Failed failed:
                writer.WriteString("code", "failed");
                writer.WriteString("reason", failed.Reason);
                break;
        }

        writer.WriteEndObject();
    }));
}
