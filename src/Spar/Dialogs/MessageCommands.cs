using System.Text.Json;
using Spar.AppWindows;
using Spar.Files;
using Spar.Runtime;

namespace Spar.Dialogs;

/// <summary>
/// The page's message dialogs, under the host contract <c>spar</c> (<c>dialogs.message</c> from
/// <c>@spar/app/sdk</c>): <c>showMessage</c>, <c>{"title","text","kind","buttons":[…],"default","cancel"}</c>, answers
/// <c>{"button":"…"}</c> with the label chosen, or the declared error <c>dismissed</c>. A host without native dialogs
/// (loopback in a browser) answers <c>dismissed</c> at once.
/// </summary>
internal static class MessageCommands
{
    public const string Show = "showMessage";

    public static bool Handles(string command) => command is Show;

    public static async ValueTask<SparOutcome> InvokeAsync(HostWindow? window, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        if (!TryRead(payload, out var request, out var problem))
        {
            return SparOutcome.FromFailure(SparFailure.InvalidRequest(problem));
        }

        if (window?.Messages is not { } messages)
        {
            return Dismissed();
        }

        var chosen = await messages.ShowAsync(request!, cancellationToken);
        return chosen is { } index ? Chosen(request!.Buttons[index]) : Dismissed();
    }

    private static SparOutcome Dismissed() => WindowCommands.Declared("dismissed", reason: null);

    private static SparOutcome Chosen(string button)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("button"u8, button);
            writer.WriteEndObject();
        }

        return SparOutcome.FromValue(buffer.WrittenMemory);
    }

    /// <summary>The request, checked as <see cref="MessageRequest"/> checks C#'s; <c>kind</c> is info, warning or error.</summary>
    internal static bool TryRead(ReadOnlyMemory<byte> payload, out MessageRequest? request, out string problem)
    {
        request = null;
        problem = Show + " takes {\"title\",\"text\",\"buttons\":[…]} with an optional kind, default and cancel.";
        try
        {
            using var document = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 4 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryString(root, "title"u8, out var title) || title is null
                || !TryString(root, "text"u8, out var text) || text is null
                || !TryString(root, "default"u8, out var defaultButton)
                || !TryString(root, "cancel"u8, out var cancelButton)
                || !TryString(root, "kind"u8, out var kindName)
                || !root.TryGetProperty("buttons"u8, out var list) || list.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            MessageKind? kind = kindName switch
            {
                null or "info" => MessageKind.Info,
                "warning" => MessageKind.Warning,
                "error" => MessageKind.Error,
                _ => null,
            };
            if (kind is null)
            {
                problem = $"A message's kind is \"info\", \"warning\" or \"error\", not \"{kindName}\".";
                return false;
            }

            var buttons = new List<string>();
            foreach (var button in list.EnumerateArray())
            {
                if (button.ValueKind != JsonValueKind.String)
                {
                    return false;
                }

                buttons.Add(button.GetString()!);
            }

            request = MessageRequest.From(title, text, kind.Value, buttons, defaultButton, cancelButton, out var invalid);
            problem = request is null ? invalid : "";
            return request is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>An optional string property: absent or null reads as null, any other kind fails.</summary>
    private static bool TryString(JsonElement root, ReadOnlySpan<byte> name, out string? value)
    {
        value = null;
        if (!root.TryGetProperty(name, out var property) || property.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = property.GetString();
        return true;
    }
}
