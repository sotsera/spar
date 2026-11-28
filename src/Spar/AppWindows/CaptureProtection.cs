using System.Text.Json;
using Spar.Files;
using Spar.Runtime;

namespace Spar.AppWindows;

/// <summary>
/// A window's capture protection as its host and its bridge share it (decision "2026-11-14, Screen-capture
/// protection"): whether the OS can exclude the window from capture, and whether it does now, which the page hears as
/// the event <see cref="CaptureCommands.Event"/> at its start and at each change.
/// </summary>
internal sealed class CaptureState(bool available)
{
    private volatile bool _protected;

    /// <summary>Whether the OS can exclude the window from capture: Windows 10 2004 and later; never Linux.</summary>
    public bool Available { get; } = available;

    /// <summary>Whether the window is excluded from capture now.</summary>
    public bool Protected
    {
        get => _protected;
        set => _protected = value;
    }

    /// <summary><c>{"available":…,"protected":…}</c>, as the page hears it.</summary>
    public ReadOnlyMemory<byte> Payload()
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteBoolean("available"u8, Available);
            writer.WriteBoolean("protected"u8, Protected);
            writer.WriteEndObject();
        }

        return buffer.WrittenMemory;
    }
}

/// <summary>
/// The page's own capture protection, under the host contract <c>spar</c> (<c>capture</c> from <c>@spar/app/sdk</c>):
/// <c>setCaptureProtection</c>, <c>{"protect":true}</c>, answers whether it took effect, as
/// <see cref="IAppWindow.SetCaptureProtectionAsync"/> does; false where the host has no window of its own.
/// </summary>
internal static class CaptureCommands
{
    public const string Set = "setCaptureProtection";

    /// <summary>The host event of a window's capture protection: <c>{"available":…,"protected":…}</c>.</summary>
    public const string Event = "capture";

    public static async ValueTask<SparOutcome> InvokeAsync(HostWindow? window, ReadOnlyMemory<byte> payload)
    {
        if (!TryRead(payload, out var protect))
        {
            return SparOutcome.FromFailure(SparFailure.InvalidRequest(Set + " takes {\"protect\":true} or {\"protect\":false}."));
        }

        var took = window?.Handle is { } handle && await handle.SetCaptureProtectionAsync(protect);
        return SparOutcome.FromValue(took ? "true"u8.ToArray() : "false"u8.ToArray());
    }

    internal static bool TryRead(ReadOnlyMemory<byte> payload, out bool protect)
    {
        protect = false;
        try
        {
            using var document = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 4 });
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("protect"u8, out var value)
                || value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                return false;
            }

            protect = value.GetBoolean();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
