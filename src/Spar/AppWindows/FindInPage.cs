using System.Text.Json;
using Spar.Files;
using Spar.Runtime;

namespace Spar.AppWindows;

/// <summary>The matches of a search: how many, and the active one's 1-based index (0 when there is none).</summary>
internal readonly record struct FindMatches(int Count, int Index)
{
    public static FindMatches None => default;
}

/// <summary>
/// A window's find in page on its engine (<c>docs/app-model.md</c> 6.8): WebView2's find API on Windows,
/// <c>WebKitFindController</c> on Linux. Callable from any thread; the host does the work on its UI thread and
/// answers with the matches once the engine has them. A new search replaces the last one.
/// </summary>
internal interface IFindInPage
{
    /// <summary>Highlights the matches of <paramref name="text"/> and makes the first active.</summary>
    Task<FindMatches> StartAsync(string text, bool matchCase);

    /// <summary>Makes the next match active, from the last to the first.</summary>
    Task<FindMatches> NextAsync();

    /// <summary>Makes the previous match active, from the first to the last.</summary>
    Task<FindMatches> PreviousAsync();

    /// <summary>Clears the highlights; nothing when no search is open.</summary>
    Task StopAsync();
}

/// <summary>
/// The page's find in page, under the host contract <c>spar</c> (<c>find</c> from <c>@spar/app/sdk</c>):
/// <list type="bullet">
/// <item><c>find</c>, <c>{"text":"…","matchCase":false}</c>: starts a search and answers <c>{"count":…,"index":…}</c>;
/// an empty text clears the last one and answers no matches.</item>
/// <item><c>findNext</c> and <c>findPrevious</c>: move the active match, wrapping, and answer the same.</item>
/// <item><c>findStop</c>: clears the highlights.</item>
/// </list>
/// A host without find (loopback) answers the declared error <c>unavailable</c> with the reason. A window with
/// <c>FindInPage()</c> sends its page the event <see cref="BarEvent"/> at its start, and the SDK then opens its find bar
/// on Ctrl+F.
/// </summary>
internal static class FindCommands
{
    public const string Start = "find";
    public const string Next = "findNext";
    public const string Previous = "findPrevious";
    public const string Stop = "findStop";

    /// <summary>The host event that tells a page its window has <c>FindInPage()</c>: <c>{}</c>, at its start.</summary>
    public const string BarEvent = "findBar";

    /// <summary>The longest text a search takes, in UTF-16 code units.</summary>
    public const int MaxTextLength = 1_000;

    public static ReadOnlyMemory<byte> BarPayload => "{}"u8.ToArray();

    public static bool Handles(string command) => command is Start or Next or Previous or Stop;

    public static async ValueTask<SparOutcome> InvokeAsync(HostWindow? window, string command, ReadOnlyMemory<byte> payload)
    {
        if (window?.Find is not { } find)
        {
            return WindowCommands.Declared(
                "unavailable", "This page's host has no find in page: it runs in the app's own desktop windows, not in a browser.");
        }

        switch (command)
        {
            case Start:
                if (!TryReadStart(payload, out var text, out var matchCase, out var problem))
                {
                    return SparOutcome.FromFailure(SparFailure.InvalidRequest(problem));
                }

                if (text.Length == 0)
                {
                    await find.StopAsync();
                    return Matches(FindMatches.None);
                }

                return Matches(await find.StartAsync(text, matchCase));
            case Next:
                return Matches(await find.NextAsync());
            case Previous:
                return Matches(await find.PreviousAsync());
            default:
                await find.StopAsync();
                return SparOutcome.FromValue(ReadOnlyMemory<byte>.Empty);
        }
    }

    /// <summary><c>{"count":…,"index":…}</c>, as the page reads the matches.</summary>
    internal static SparOutcome Matches(FindMatches matches)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("count"u8, matches.Count);
            writer.WriteNumber("index"u8, matches.Index);
            writer.WriteEndObject();
        }

        return SparOutcome.FromValue(buffer.WrittenMemory);
    }

    /// <summary><c>find</c>'s request: a string <c>text</c> of at most <see cref="MaxTextLength"/>, and an optional boolean <c>matchCase</c>.</summary>
    internal static bool TryReadStart(ReadOnlyMemory<byte> payload, out string text, out bool matchCase, out string problem)
    {
        text = "";
        matchCase = false;
        problem = Start + " takes {\"text\":\"…\",\"matchCase\":false}.";
        try
        {
            using var document = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 4 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("text"u8, out var textValue)
                || textValue.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            if (root.TryGetProperty("matchCase"u8, out var caseValue))
            {
                if (caseValue.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    return false;
                }

                matchCase = caseValue.GetBoolean();
            }

            text = textValue.GetString()!;
        }
        catch (JsonException)
        {
            return false;
        }

        if (text.Length > MaxTextLength)
        {
            problem = $"A search is at most {MaxTextLength} characters; this one is {text.Length}.";
            return false;
        }

        return true;
    }
}
