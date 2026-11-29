using Spar.Dialogs;

namespace Spar;

/// <summary>The icon of a message dialog, where the OS shows one (Windows).</summary>
public enum MessageKind
{
    Info,
    Warning,
    Error,
}

/// <summary>
/// A native message dialog: its title, its text and its buttons, by their labels. <see cref="Default"/> is the button
/// Enter chooses, the first when null; <see cref="Cancel"/> the one Escape and the dialog's close button choose, which
/// otherwise close it as <see cref="DialogError.Dismissed"/>. Both name one of <see cref="Buttons"/>.
/// </summary>
public sealed record MessageOptions(string Title, string Text, IReadOnlyList<string> Buttons, string? Default = null)
{
    public MessageKind Kind { get; init; } = MessageKind.Info;

    public string? Cancel { get; init; }
}

/// <summary>Why a message dialog gave no button.</summary>
public closed record DialogError
{
    /// <summary>The user closed the dialog without choosing a button (Escape or its close button, with no cancel button).</summary>
    public sealed record Dismissed : DialogError;

    /// <summary>
    /// No dialog can be shown: the app has no window yet, or its host shows none (a page in a browser during
    /// development).
    /// </summary>
    public sealed record Unavailable(string Reason) : DialogError;
}

/// <summary>
/// Native message dialogs (<c>docs/app-model.md</c> 6.5), owned by the window the current call came from, or by the
/// main window for a call that has none (a service's own work), and shown without blocking its thread: a task dialog on
/// Windows, <c>GtkAlertDialog</c> on Linux. Inject it into a contract
/// or a service. Under the test host every dialog is answered by the test (<c>app.Dialogs</c>).
/// </summary>
public interface IDialogs
{
    /// <summary>
    /// Shows the message and answers the label of the button chosen. Options that are not valid (no buttons, an empty
    /// or repeated label, a default or cancel that is not one of the buttons, more than 6 buttons, labels over 64
    /// characters, a title over 256 or a text over 4,096) throw <see cref="ArgumentException"/>. Cancelling takes the
    /// dialog down.
    /// </summary>
    Task<Result<string, DialogError>> MessageAsync(MessageOptions options, CancellationToken cancellationToken);
}
