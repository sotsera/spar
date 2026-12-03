using Microsoft.Extensions.DependencyInjection;

namespace Spar.Actions;

/// <summary>A C# action as <c>Program.cs</c> declared it: what the page's menus and shortcuts and the tray run.</summary>
internal sealed record SparAction(string Id, string Label, Shortcut? Shortcut, Func<IServiceProvider, CancellationToken, Task> Run);

/// <summary>
/// The app's C# actions (decision "M3e's decide-first questions", item 4), by id: declared in <c>Program.cs</c> with
/// <see cref="SparBuilder.Action{TService}(string, string, System.Action{TService}, Shortcut?)"/>, run by the page
/// (<c>@spar/app/actions</c>, its menus and shortcuts) and by the tray. An id is declared once; the tray's own items
/// with a handler share the ids, so they are checked here too.
/// </summary>
internal sealed class SparActions
{
    /// <summary>The most characters a label may have, as the page's menus take.</summary>
    public const int MaxLabel = 256;

    private readonly Dictionary<string, SparAction> _actions = new(StringComparer.Ordinal);

    /// <summary>The ids the tray's own items took, with their labels, for the duplicate check.</summary>
    private readonly Dictionary<string, string> _trayItems = new(StringComparer.Ordinal);

    public IReadOnlyCollection<SparAction> All => _actions.Values;

    public bool TryGet(string id, out SparAction action) => _actions.TryGetValue(id, out action!);

    public bool Contains(string id) => _actions.ContainsKey(id);

    public void Add(SparAction action)
    {
        CheckId(action.Id);
        CheckLabel(action.Id, action.Label);
        CheckShortcut(action);
        if (_actions.TryGetValue(action.Id, out var existing) || _trayItems.TryGetValue(action.Id, out _))
        {
            var first = existing?.Label ?? _trayItems[action.Id];
            throw new InvalidOperationException($"The action '{action.Id}' (\"{action.Label}\") is declared twice; the first is \"{first}\". Give each action and tray item its own id.");
        }

        _actions.Add(action.Id, action);
    }

    /// <summary>Takes a tray item's id, which must not be an action's or another item's.</summary>
    public void AddTrayItem(string id, string label)
    {
        CheckId(id);
        CheckLabel(id, label);
        if (_actions.TryGetValue(id, out var action) || _trayItems.ContainsKey(id))
        {
            var first = action?.Label ?? _trayItems[id];
            throw new InvalidOperationException($"The tray item '{id}' (\"{label}\") takes an id already declared, by \"{first}\". Give each action and tray item its own id, or name the action with .Item(\"{id}\").");
        }

        _trayItems.Add(id, label);
    }

    /// <summary>
    /// Runs an action in a scope of its own, on the thread pool: a tray click arrives on the window's UI thread, which
    /// the action never holds. Its exception, and its cancellation, reach the caller.
    /// </summary>
    public static async Task RunAsync(SparAction action, IServiceProvider services, CancellationToken cancellationToken)
    {
        await Task.Run(async () =>
        {
            await using var scope = services.CreateAsyncScope();
            await action.Run(scope.ServiceProvider, cancellationToken);
        }, cancellationToken);
    }

    /// <summary>An id is a property of the page's <c>backendActions</c>: camelCase ASCII letters and digits.</summary>
    internal static void CheckId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        var valid = id.Length is > 0 and <= 64 && char.IsAsciiLetterLower(id[0]) && id.All(char.IsAsciiLetterOrDigit);
        if (!valid)
        {
            throw new ArgumentException($"'{id}' is not an action's id: camelCase ASCII letters and digits, starting with a lower-case letter, at most 64 characters, such as \"pauseMonitoring\".", nameof(id));
        }
    }

    private static void CheckLabel(string id, string label)
    {
        ArgumentNullException.ThrowIfNull(label);
        if (label.Length is 0 or > MaxLabel || label.Contains('\n') || label.Contains('\r'))
        {
            throw new ArgumentException($"The action '{id}' needs a label of 1 to {MaxLabel} characters on one line.", nameof(label));
        }
    }

    private static void CheckShortcut(SparAction action)
    {
        if (action.Shortcut is { } shortcut && shortcut.Windows is null && shortcut.Linux is null && string.IsNullOrWhiteSpace(shortcut.Default))
        {
            throw new ArgumentException($"The action '{action.Id}' has an empty shortcut; leave it out, or give one such as \"Ctrl+Shift+P\".", "shortcut");
        }
    }
}
