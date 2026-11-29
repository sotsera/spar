namespace Spar;

/// <summary>The icon of a message dialog, where the OS shows one.</summary>
public enum MessageKind
{
    Info,
    Warning,
    Error,
}

/// <summary>Why a message dialog gave no button.</summary>
public closed record DialogError
{
    /// <summary>The user closed the dialog without choosing a button.</summary>
    public sealed record Dismissed : DialogError;

    /// <summary>No dialog can be shown: the app has no window yet.</summary>
    public sealed record Unavailable(string Reason) : DialogError;
}

/// <summary>A native message dialog: title, text, named buttons, the default one, the icon and the cancel button.</summary>
public sealed record MessageOptions(string Title, string Text, IReadOnlyList<string> Buttons, string? Default = null)
{
    public MessageKind Kind { get; init; } = MessageKind.Info;

    public string? Cancel { get; init; }
}

/// <summary>Native message dialogs owned by the window, never blocking its thread; injectable.</summary>
public interface IDialogs
{
    Task<Result<string, DialogError>> MessageAsync(MessageOptions options, CancellationToken cancellationToken);
}
