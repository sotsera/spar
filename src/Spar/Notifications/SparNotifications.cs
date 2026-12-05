namespace Spar.Notifications;

/// <summary>
/// A desktop host's notifications (Windows' toasts; the desktop's notifications on Linux), off any window's UI thread.
/// The fields were checked (<see cref="NotificationRules"/>). The test host replaces it with <c>app.Notifications</c>,
/// which shows nothing.
/// </summary>
internal interface INativeNotifications
{
    /// <summary>Why this run shows none, such as a black-box test's moved user folders; null when it shows them.</summary>
    string? Unavailable { get; }

    Task<Result<NotificationError>> ShowAsync(Notification notification, CancellationToken cancellationToken);

    Task RemoveAsync(string id, CancellationToken cancellationToken);
}

/// <summary>Whether <c>Program.cs</c> declared <c>spar.Notifications()</c>, as a singleton the services read.</summary>
internal sealed record NotificationsDeclaration(bool Declared);

/// <summary>
/// Spar's <see cref="INotifications"/>: the app's declaration and the fields' rules, then the host's notifications. A
/// host without any (a page in a browser during development, Linux before M4b step 6) answers
/// <see cref="NotificationError.Failed"/>.
/// </summary>
internal sealed class SparNotifications(NotificationsDeclaration declaration, INativeNotifications? native = null) : INotifications
{
    private const string NotDeclared = "the app does not declare spar.Notifications() in Program.cs";
    private const string NoNotifications = "This host shows no notifications (a page in a browser during development).";

    public async Task<Result<NotificationError>> ShowAsync(Notification notification, CancellationToken cancellationToken)
    {
        NotificationRules.Check(notification);
        if (Refusal() is { } refusal)
        {
            return refusal;
        }

        return await native!.ShowAsync(notification, cancellationToken);
    }

    public async Task RemoveAsync(string id, CancellationToken cancellationToken)
    {
        NotificationRules.CheckId(id, nameof(id));
        if (Refusal() is null)
        {
            await native!.RemoveAsync(id, cancellationToken);
        }
    }

    /// <summary>Why nothing may be shown, or null when the host may show it.</summary>
    private NotificationError? Refusal()
    {
        if (!declaration.Declared)
        {
            return new NotificationError.NotAllowed(NotDeclared);
        }

        if (native is null)
        {
            return new NotificationError.Failed(NoNotifications);
        }

        return native.Unavailable is { } reason ? new NotificationError.NotAllowed(reason) : null;
    }
}

/// <summary>
/// The rules on a notification's fields (<c>docs/app-model.md</c> 3.26), the same for C# and the page: a title of 1 to
/// 256 characters on one line, a body of at most 1,024, ids of 1 to 64 letters, digits, <c>.</c>, <c>_</c> and
/// <c>-</c> (Windows keeps a toast's tag to 64 characters), at most three buttons with distinct ids and labels of 1 to
/// 64 characters on one line. No control characters but the body's line breaks.
/// </summary>
internal static class NotificationRules
{
    public const int MaxTitle = 256;
    public const int MaxBody = 1024;
    public const int MaxId = 64;
    public const int MaxLabel = 64;
    public const int MaxButtons = 3;

    /// <summary>Throws <see cref="ArgumentException"/> naming the first field that breaks a rule.</summary>
    public static void Check(Notification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        if (Problem(notification) is { } problem)
        {
            throw new ArgumentException(problem, nameof(notification));
        }
    }

    /// <summary>Throws <see cref="ArgumentException"/> when <paramref name="id"/> is not a notification's id.</summary>
    public static void CheckId(string id, string parameter)
    {
        ArgumentNullException.ThrowIfNull(id, parameter);
        if (IdProblem(id, "The notification's id") is { } problem)
        {
            throw new ArgumentException(problem, parameter);
        }
    }

    /// <summary>What breaks a rule, as a sentence; null when nothing does.</summary>
    public static string? Problem(Notification notification)
    {
        if (TextProblem(notification.Title, "title", MaxTitle, lines: false) is { } title)
        {
            return title;
        }

        if (notification.Body is { } body && body.Length > 0 && TextProblem(body, "body", MaxBody, lines: true) is { } bodyProblem)
        {
            return bodyProblem;
        }

        if (notification.Id is { } id && IdProblem(id, "The notification's id") is { } idProblem)
        {
            return idProblem;
        }

        return ButtonsProblem(notification.Buttons);
    }

    /// <summary>Why <paramref name="id"/> is not an id, or null.</summary>
    public static string? IdProblem(string id, string what)
    {
        if (id.Length is 0 or > MaxId)
        {
            return $"{what} has 1 to {MaxId} characters; '{Shorten(id)}' has {id.Length}.";
        }

        foreach (var c in id)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-'))
            {
                return $"{what} holds only letters, digits, '.', '_' and '-'; '{Shorten(id)}' has '{c}'.";
            }
        }

        return null;
    }

    private static string? ButtonsProblem(IReadOnlyList<NotificationButton>? buttons)
    {
        if (buttons is null)
        {
            return "The notification's buttons are a list, empty for none.";
        }

        if (buttons.Count > MaxButtons)
        {
            return $"A notification has at most {MaxButtons} buttons; this one has {buttons.Count}.";
        }

        for (var i = 0; i < buttons.Count; i++)
        {
            if (buttons[i] is not { } button)
            {
                return "A notification's button is null.";
            }

            if (IdProblem(button.Id ?? "", "A button's id") is { } idProblem)
            {
                return idProblem;
            }

            if (TextProblem(button.Label, $"label of button '{button.Id}'", MaxLabel, lines: false) is { } labelProblem)
            {
                return labelProblem;
            }

            for (var j = 0; j < i; j++)
            {
                if (buttons[j].Id == button.Id)
                {
                    return $"Two of the notification's buttons have the id '{button.Id}'.";
                }
            }
        }

        return null;
    }

    private static string? TextProblem(string? text, string what, int max, bool lines)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return $"The notification's {what} is empty.";
        }

        if (text.Length > max)
        {
            return $"The notification's {what} has at most {max} characters; it has {text.Length}.";
        }

        foreach (var c in text)
        {
            if (lines && c == '\n')
            {
                continue;
            }

            if (char.IsControl(c))
            {
                return lines
                    ? $"The notification's {what} holds a control character (U+{(int)c:X4}); only line breaks ('\\n') are kept."
                    : $"The notification's {what} is one line, without control characters (U+{(int)c:X4}).";
            }
        }

        return null;
    }

    private static string Shorten(string text) => text.Length <= 24 ? text : text[..24] + "…";
}
