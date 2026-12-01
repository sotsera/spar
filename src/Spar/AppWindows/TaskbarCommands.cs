using System.Text.Json;
using Spar.Files;
using Spar.Runtime;

namespace Spar.AppWindows;

/// <summary>
/// The page's own taskbar (<c>taskbar</c> from <c>@spar/app/sdk</c>, docs/app-model.md 3.10), under the host contract
/// <c>spar</c>, acting on the calling window's <see cref="IAppWindow.Taskbar"/>:
/// <list type="bullet">
/// <item><c>setTaskbarProgress</c>, <c>{"value":0.4}</c> (clamped to 0–1) or <c>{"state":"indeterminate"}</c>,
/// <c>"paused"</c> or <c>"error"</c>;</item>
/// <item><c>clearTaskbarProgress</c>;</item>
/// <item><c>setTaskbarBadge</c>, <c>{"count":3}</c>, <c>null</c> or 0 to clear it.</item>
/// </list>
/// Each answers at once with no value; a page with no window of the app's (in a browser) changes nothing. The page hears
/// whether its window can show them as the event <see cref="Event"/>, <c>{"available":…}</c>, as it opens.
/// </summary>
internal static class TaskbarCommands
{
    public const string SetProgress = "setTaskbarProgress";
    public const string ClearProgress = "clearTaskbarProgress";
    public const string SetBadge = "setTaskbarBadge";

    /// <summary>The host event of a window's taskbar: <c>{"available":…}</c>, at the document's start.</summary>
    public const string Event = "taskbar";

    /// <summary>The largest badge count the page may give: more than enough for "99+".</summary>
    private const int MaxCount = 1_000_000;

    public static bool Handles(string command) => command is SetProgress or ClearProgress or SetBadge;

    public static SparOutcome Invoke(HostWindow? window, string command, ReadOnlyMemory<byte> payload)
    {
        var taskbar = window?.Handle?.Taskbar;
        switch (command)
        {
            case ClearProgress:
                taskbar?.ClearProgress();
                return Done;
            case SetProgress when ReadProgress(payload) is { } progress:
                if (progress.State is { } state)
                {
                    taskbar?.SetProgressState(state);
                }
                else
                {
                    taskbar?.SetProgress(progress.Value);
                }

                return Done;
            case SetProgress:
                return Invalid(SetProgress + " takes {\"value\":0.4} (0 to 1) or {\"state\":\"indeterminate\"}, \"paused\" or \"error\".");
            case SetBadge when ReadCount(payload, out var count):
                taskbar?.SetBadge(count);
                return Done;
            default:
                return Invalid(SetBadge + $" takes {{\"count\":3}} (0 to {MaxCount}) or {{\"count\":null}}.");
        }
    }

    /// <summary><c>{"available":…}</c>, as the page hears it.</summary>
    public static ReadOnlyMemory<byte> Payload(bool available) =>
        available ? "{\"available\":true}"u8.ToArray() : "{\"available\":false}"u8.ToArray();

    private static SparOutcome Done => SparOutcome.FromValue(ReadOnlyMemory<byte>.Empty);

    private static SparOutcome Invalid(string problem) => SparOutcome.FromFailure(SparFailure.InvalidRequest(problem));

    private static (double Value, TaskbarProgress? State)? ReadProgress(ReadOnlyMemory<byte> payload)
    {
        if (Object(payload) is not { } root)
        {
            return null;
        }

        if (root.TryGetProperty("value"u8, out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetDouble(out var share) && double.IsFinite(share))
        {
            return (share, null);
        }

        if (!root.TryGetProperty("state"u8, out var state) || state.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        TaskbarProgress? named = state.GetString() switch
        {
            "indeterminate" => TaskbarProgress.Indeterminate,
            "paused" => TaskbarProgress.Paused,
            "error" => TaskbarProgress.Error,
            _ => null,
        };
        return named is { } progress ? (0, progress) : null;
    }

    private static bool ReadCount(ReadOnlyMemory<byte> payload, out int? count)
    {
        count = null;
        if (Object(payload) is not { } root || !root.TryGetProperty("count"u8, out var value))
        {
            return false;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number) || number is < 0 or > MaxCount)
        {
            return false;
        }

        count = number;
        return true;
    }

    /// <summary>The payload's object, cloned, or null when it is not one.</summary>
    private static JsonElement? Object(ReadOnlyMemory<byte> payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 4 });
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
