namespace Spar.Notifications;

/// <summary>
/// What a notification carries back when it is clicked: its id and the button's, as <c>id=…&amp;button=…</c> (either
/// left out when there is none, so a body click on a notification without an id carries the empty string). Windows'
/// toast keeps it as the toast's <c>launch</c> and each button's <c>arguments</c>; Linux uses it as each action's key.
/// The ids hold only letters, digits, <c>.</c>, <c>_</c> and <c>-</c> (<see cref="NotificationRules"/>), so nothing is
/// escaped. Any program of the same user can send the app a click, so <see cref="Read"/> takes exactly this shape.
/// </summary>
internal static class NotificationArguments
{
    /// <summary>The most a click may carry: both ids at their longest, their keys and the separator.</summary>
    public const int MaxLength = 3 + NotificationRules.MaxId + 1 + 7 + NotificationRules.MaxId;

    public static string Write(string? id, string? button)
    {
        var parts = new List<string>(2);
        if (id is not null)
        {
            parts.Add("id=" + id);
        }

        if (button is not null)
        {
            parts.Add("button=" + button);
        }

        return string.Join('&', parts);
    }

    /// <summary>The click's notification and button ids; null when <paramref name="arguments"/> is not one <see cref="Write"/> makes.</summary>
    public static (string? Id, string? Button)? Read(string? arguments)
    {
        if (arguments is null || arguments.Length > MaxLength)
        {
            return null;
        }

        string? id = null;
        string? button = null;
        if (arguments.Length == 0)
        {
            return (id, button);
        }

        foreach (var part in arguments.Split('&'))
        {
            var separator = part.IndexOf('=', StringComparison.Ordinal);
            if (separator <= 0)
            {
                return null;
            }

            var value = part[(separator + 1)..];
            if (NotificationRules.IdProblem(value, "An id") is not null)
            {
                return null;
            }

            switch (part[..separator])
            {
                case "id" when id is null && button is null:
                    id = value;
                    break;
                case "button" when button is null:
                    button = value;
                    break;
                default:
                    return null;
            }
        }

        return (id, button);
    }
}
