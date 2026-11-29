using Spar.AppWindows;
using Spar.Files;
using Spar.Runtime;

namespace Spar.Dialogs;

/// <summary>
/// A message dialog as a host shows it: its buttons by label, the default button's index, and the cancel button's or
/// -1 for none. Its limits keep a page from filling the screen: a title of at most <see cref="MaxTitleLength"/>
/// characters, a text of at most <see cref="MaxTextLength"/>, 1 to <see cref="MaxButtons"/> buttons of 1 to
/// <see cref="MaxButtonLength"/> characters each, all different.
/// </summary>
internal sealed record MessageRequest
{
    public const int MaxTitleLength = 256;
    public const int MaxTextLength = 4_096;
    public const int MaxButtons = 6;
    public const int MaxButtonLength = 64;

    private MessageRequest(string title, string text, MessageKind kind, IReadOnlyList<string> buttons, int defaultButton, int cancelButton)
    {
        Title = title;
        Text = text;
        Kind = kind;
        Buttons = buttons;
        DefaultButton = defaultButton;
        CancelButton = cancelButton;
    }

    public string Title { get; }

    public string Text { get; }

    public MessageKind Kind { get; }

    public IReadOnlyList<string> Buttons { get; }

    /// <summary>The index of the button Enter chooses.</summary>
    public int DefaultButton { get; }

    /// <summary>The index of the button Escape and the close button choose; -1 when they dismiss the dialog.</summary>
    public int CancelButton { get; }

    /// <summary>The request for <paramref name="options"/>, or why there is none.</summary>
    internal static MessageRequest? From(MessageOptions options, out string problem)
    {
        ArgumentNullException.ThrowIfNull(options);
        return From(options.Title, options.Text, options.Kind, options.Buttons, options.Default, options.Cancel, out problem);
    }

    internal static MessageRequest? From(
        string? title, string? text, MessageKind kind, IReadOnlyList<string>? buttons, string? defaultButton, string? cancelButton, out string problem)
    {
        problem = "";
        if (title is null || title.Length > MaxTitleLength)
        {
            problem = $"A message's title is a string of at most {MaxTitleLength} characters.";
            return null;
        }

        if (text is null || text.Length > MaxTextLength)
        {
            problem = $"A message's text is a string of at most 4,096 characters.";
            return null;
        }

        if (buttons is null || buttons.Count is 0 or > MaxButtons)
        {
            problem = $"A message has 1 to {MaxButtons} buttons.";
            return null;
        }

        var labels = new HashSet<string>(StringComparer.Ordinal);
        foreach (var button in buttons)
        {
            if (string.IsNullOrEmpty(button) || button.Length > MaxButtonLength || !labels.Add(button))
            {
                problem = $"A message's buttons are labels of 1 to {MaxButtonLength} characters, each different; \"{button}\" is not.";
                return null;
            }
        }

        var copy = buttons.ToArray();
        var defaultIndex = defaultButton is null ? 0 : Array.IndexOf(copy, defaultButton);
        var cancelIndex = cancelButton is null ? -1 : Array.IndexOf(copy, cancelButton);
        if (defaultIndex < 0 || (cancelButton is not null && cancelIndex < 0))
        {
            problem = $"A message's default and cancel buttons are among its buttons ({string.Join(", ", copy)}).";
            return null;
        }

        return new MessageRequest(title, text, kind, copy, defaultIndex, cancelIndex);
    }
}

/// <summary>
/// A host's message dialogs for one window: shown owned by it, never blocking its thread. Answers the index of the
/// button chosen, or null when the dialog was dismissed (Escape or its close button without a cancel button, or the
/// call cancelled). The test host registers a fake of its own as a service, which every window then uses instead.
/// </summary>
internal interface INativeMessages
{
    Task<int?> ShowAsync(MessageRequest request, CancellationToken cancellationToken);
}

/// <summary>Spar's <see cref="IDialogs"/>: owned by the call's window, or the main window for a call without one.</summary>
internal sealed class SparDialogs(SparCall call, IWindows windows) : IDialogs
{
    public async Task<Result<string, DialogError>> MessageAsync(MessageOptions options, CancellationToken cancellationToken)
    {
        if (MessageRequest.From(options, out var problem) is not { } request)
        {
            throw new ArgumentException(problem, nameof(options));
        }

        var window = call.HostWindow ?? MainWindow();
        if (window is null)
        {
            return new DialogError.Unavailable("The app has no window to show a message over yet.");
        }

        if (window.Messages is not { } messages)
        {
            return new DialogError.Unavailable("This window's host shows no message dialogs.");
        }

        var shown = await messages.ShowAsync(request, cancellationToken);
        return shown is { } index ? request.Buttons[index] : new DialogError.Dismissed();
    }

    private HostWindow? MainWindow()
    {
        try
        {
            return (windows.Main as AppWindowHandle)?.HostWindow;
        }
        catch (InvalidOperationException)
        {
            // Before the main window exists (a test without the Window surface).
            return null;
        }
    }
}
