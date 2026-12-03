using Microsoft.Extensions.DependencyInjection;
using Spar.Actions;

namespace Spar;

/// <summary>What a tray click or menu item does without app code.</summary>
public enum TrayAction
{
    /// <summary>Shows the main window, hidden or minimized, and brings it to the front.</summary>
    ShowWindow,

    /// <summary>Quits through the normal shutdown: the main window's close request, its guards included.</summary>
    Quit,
}

/// <summary>
/// The notification-area icon (<c>docs/app-model.md</c> 3.5), declared in <c>SparApplication.Create</c> with
/// <see cref="SparBuilder.Tray"/>: its icon, a PNG of the app's that the build embeds, so give its path as a constant;
/// its tooltip; what a click does; and its menu. App services change it at run time through <see cref="ITray"/>.
/// </summary>
public sealed class TrayOptions
{
    /// <summary>The most characters a tooltip may have: Windows shows no more.</summary>
    public const int MaxTooltip = 127;

    internal TrayOptions(SparActions actions)
    {
        Items = new TrayMenu(actions);
    }

    /// <summary>The icon's path in the project, as <c>Program.cs</c> gave it; the build embeds the file.</summary>
    internal string? IconPath { get; private set; }

    internal string TooltipText { get; private set; } = "";

    internal TrayAction Activate { get; private set; } = TrayAction.ShowWindow;

    internal TrayMenu Items { get; }

    /// <summary>The icon's PNG, read from the app's assembly at start (a test may set it).</summary>
    internal ReadOnlyMemory<byte> IconPng { get; set; }

    /// <summary>
    /// The icon: a PNG in the project, such as <c>"assets/tray.png"</c>, that the build embeds in the app. Give it as a
    /// constant. A square of 32 or 64 pixels reads well at every scale: Windows makes the small icon of the screen's
    /// scale from it, and Linux hosts scale it to their panel.
    /// </summary>
    public TrayOptions Icon(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        IconPath = path;
        return this;
    }

    /// <summary>The tooltip, at most <see cref="MaxTooltip"/> characters; <see cref="ITray.SetTooltip"/> changes it.</summary>
    public TrayOptions Tooltip(string text)
    {
        TooltipText = CheckTooltip(text);
        return this;
    }

    /// <summary>
    /// What a click on the icon does; <see cref="TrayAction.ShowWindow"/> by default. Some Linux panels send no clicks
    /// and only show the menu, so the same action belongs in the menu too.
    /// </summary>
    public TrayOptions OnActivate(TrayAction action)
    {
        Activate = action;
        return this;
    }

    /// <summary>The menu, in order: built-in actions, C# actions by id, items with a handler, separators.</summary>
    public TrayOptions Menu(Action<TrayMenu> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(Items);
        return this;
    }

    internal static string CheckTooltip(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > MaxTooltip || text.Contains('\0'))
        {
            throw new ArgumentException($"A tray tooltip has at most {MaxTooltip} characters, Windows' limit; this one has {text.Length}.", nameof(text));
        }

        return text;
    }
}

/// <summary>An item of the tray menu: a built-in action, a C# action, an item with its own handler, or a separator.</summary>
internal sealed record TrayEntry(string? Id, string Label, TrayAction? BuiltIn, string? ActionId, Func<IServiceProvider, CancellationToken, Task>? Run)
{
    public static readonly TrayEntry Separator = new(null, "", null, null, null);

    public bool IsSeparator => ReferenceEquals(this, Separator);
}

/// <summary>The tray menu, in order (<see cref="TrayOptions.Menu"/>).</summary>
public sealed class TrayMenu
{
    /// <summary>The most items a tray menu may have.</summary>
    public const int MaxItems = 64;

    private readonly List<TrayEntry> _entries = [];
    private readonly SparActions _actions;

    internal TrayMenu(SparActions actions)
    {
        _actions = actions;
    }

    internal IReadOnlyList<TrayEntry> Entries => _entries;

    /// <summary>A built-in action: <see cref="TrayAction.ShowWindow"/> or <see cref="TrayAction.Quit"/>, with its label.</summary>
    public TrayMenu Item(string label, TrayAction action)
    {
        CheckLabel(label);
        return Add(new TrayEntry(null, label, action, null, null));
    }

    /// <summary>
    /// A C# action declared with <c>spar.Action</c>, by its id, with its label; <see cref="ITray"/> changes it by the
    /// same id. The id is checked when the app starts, so the action may be declared after the tray.
    /// </summary>
    public TrayMenu Item(string actionId)
    {
        SparActions.CheckId(actionId);
        return Add(new TrayEntry(actionId, "", null, actionId, null));
    }

    /// <summary>
    /// An item of the tray only, whose handler gets a service from the app's container, on a thread of the pool.
    /// <paramref name="id"/> lets <see cref="ITray"/> change it later; it is unique among the app's C# actions too.
    /// </summary>
    public TrayMenu Item<TService>(string id, string label, Action<TService> handler)
        where TService : notnull
    {
        ArgumentNullException.ThrowIfNull(handler);
        _actions.AddTrayItem(id, label);
        return Add(new TrayEntry(id, label, null, null, (services, _) =>
        {
            handler(services.GetRequiredService<TService>());
            return Task.CompletedTask;
        }));
    }

    public TrayMenu Separator() => Add(TrayEntry.Separator);

    private TrayMenu Add(TrayEntry entry)
    {
        if (_entries.Count >= MaxItems)
        {
            throw new InvalidOperationException($"A tray menu has at most {MaxItems} items.");
        }

        _entries.Add(entry);
        return this;
    }

    private static void CheckLabel(string label)
    {
        ArgumentNullException.ThrowIfNull(label);
        if (label.Length is 0 or > SparActions.MaxLabel || label.Contains('\n') || label.Contains('\r'))
        {
            throw new ArgumentException($"A tray item needs a label of 1 to {SparActions.MaxLabel} characters on one line.", nameof(label));
        }
    }
}
