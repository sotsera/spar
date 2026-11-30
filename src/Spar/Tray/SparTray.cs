using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spar.Actions;
using Spar.AppWindows;

namespace Spar.TrayIcons;

/// <summary>
/// A host's notification-area icon (decision "The menus and tray design, from the menus-tray spike"): it shows the
/// icon of <see cref="SparTray"/> and calls back its <see cref="SparTray.Activate"/> and <see cref="SparTray.Choose"/>.
/// The Windows host's is <c>Shell_NotifyIcon</c>, the Linux host's a StatusNotifierItem, the test host's a fake.
/// </summary>
internal interface INativeTray
{
    /// <summary>Whether the desktop shows the icon now: false where it has no tray, or while its panel restarts.</summary>
    bool IsAvailable { get; }

    /// <summary>Shows the icon, with <paramref name="tray"/>'s tooltip and menu; called once.</summary>
    void Show(SparTray tray);

    /// <summary>The tooltip or an item's state changed.</summary>
    void Update();

    /// <summary>Removes the icon; called once, on every way out.</summary>
    void Remove();
}

/// <summary>
/// The app's tray (<c>docs/app-model.md</c> 3.5), whatever the host: what <c>Program.cs</c> declared, the state
/// <see cref="ITray"/> changes, and what a click and a menu choice run. A built-in action uses the main window
/// (<see cref="IWindows"/>), a C# action or an item's handler runs on the pool in a scope of its own, its exception
/// logged. Without <c>spar.Tray</c>, or without a host tray, nothing shows and <see cref="IsAvailable"/> is false.
/// </summary>
internal sealed class SparTray : ITray
{
    private readonly Lock _gate = new();
    private readonly TrayOptions? _options;
    private readonly SparActions _actions;
    private readonly IServiceProvider _services;
    private readonly INativeTray? _native;
    private readonly ILogger? _log;
    private readonly Dictionary<string, bool> _checked = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _enabled = new(StringComparer.Ordinal);
    private string _tooltip;
    private int _shown;

    public SparTray(TrayOptions? options, SparActions actions, IServiceProvider services, INativeTray? native)
    {
        _options = options;
        _actions = actions;
        _services = services;
        _native = native;
        _log = services.GetService<ILoggerFactory>()?.CreateLogger("Spar.Tray");
        _tooltip = options?.TooltipText ?? "";
    }

    /// <summary>Whether <c>Program.cs</c> declared a tray.</summary>
    public bool IsDeclared => _options is not null;

    /// <summary>The icon's PNG, as the build embedded it.</summary>
    public ReadOnlyMemory<byte> Icon => _options?.IconPng ?? ReadOnlyMemory<byte>.Empty;

    /// <summary>What a click on the icon does.</summary>
    public TrayAction ActivateAction => _options?.Activate ?? TrayAction.ShowWindow;

    public string Tooltip
    {
        get
        {
            lock (_gate)
            {
                return _tooltip;
            }
        }
    }

    public bool IsAvailable => _options is not null && Volatile.Read(ref _shown) == 1 && _native is { IsAvailable: true };

    /// <summary>The menu as the user sees it now: an item's id is its own, or <c>#</c> and its place for a built-in one.</summary>
    public IReadOnlyList<MenuItem> Menu()
    {
        var entries = _options?.Items.Entries ?? [];
        var items = new List<MenuItem>(entries.Count);
        lock (_gate)
        {
            for (var index = 0; index < entries.Count; index++)
            {
                var entry = entries[index];
                if (entry.IsSeparator)
                {
                    items.Add(MenuItem.Separator);
                    continue;
                }

                var id = entry.Id ?? "#" + index;
                var enabled = entry.Id is null || !_enabled.TryGetValue(entry.Id, out var on) || on;
                var isChecked = entry.Id is not null && _checked.TryGetValue(entry.Id, out var mark) && mark;
                items.Add(new MenuItem(id, LabelOf(entry), null, enabled, isChecked, null));
            }
        }

        return items;
    }

    /// <summary>Shows the icon once the host can: after its main window exists. Nothing without a declared tray.</summary>
    public void Start()
    {
        if (_options is null || _native is null || Interlocked.Exchange(ref _shown, 1) == 1)
        {
            return;
        }

        if (!_options.Items.Entries.Any(entry => entry.BuiltIn == _options.Activate))
        {
            _log?.LogWarning(
                "The tray's click runs {Action}, which its menu does not have: some Linux panels send no clicks, so add .Item(\"…\", TrayAction.{Action}) to the menu.",
                _options.Activate, _options.Activate);
        }

        _native.Show(this);
    }

    /// <summary>Removes the icon; safe to call on every way out, more than once.</summary>
    public void Stop()
    {
        if (Interlocked.Exchange(ref _shown, 0) == 1)
        {
            _native!.Remove();
        }
    }

    /// <summary>A click on the icon (a host's thread): runs <see cref="TrayOptions.OnActivate"/>'s action.</summary>
    public void Activate() => RunBuiltIn(ActivateAction);

    /// <summary>
    /// A menu item chosen (a host's thread), by its id in <see cref="Menu"/>: false for an id the menu does not have or
    /// a disabled item, which runs nothing.
    /// </summary>
    public bool Choose(string id)
    {
        var entries = _options?.Items.Entries ?? [];
        var item = Menu().FirstOrDefault(candidate => candidate.Id == id && !candidate.IsSeparator);
        if (item is null || !item.Enabled)
        {
            return false;
        }

        var entry = id.StartsWith('#') ? entries[int.Parse(id.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture)] : entries.First(candidate => candidate.Id == id);
        if (entry.BuiltIn is { } builtIn)
        {
            RunBuiltIn(builtIn);
        }
        else if (entry.ActionId is { } actionId && _actions.TryGet(actionId, out var action))
        {
            _ = RunLoggedAsync(action);
        }
        else if (entry.Run is { } run)
        {
            _ = RunLoggedAsync(new SparAction(entry.Id!, entry.Label, null, run));
        }

        return true;
    }

    public void SetTooltip(string text)
    {
        TrayOptions.CheckTooltip(text);
        lock (_gate)
        {
            _tooltip = text;
        }

        Changed();
    }

    public void SetChecked(string itemId, bool isChecked)
    {
        CheckItem(itemId);
        lock (_gate)
        {
            _checked[itemId] = isChecked;
        }

        Changed();
    }

    public void SetEnabled(string itemId, bool isEnabled)
    {
        CheckItem(itemId);
        lock (_gate)
        {
            _enabled[itemId] = isEnabled;
        }

        Changed();
    }

    /// <summary>The tray's own checks once <c>Program.cs</c> ran: every C# action the menu names is declared.</summary>
    internal static void Resolve(TrayOptions options, SparActions actions)
    {
        foreach (var entry in options.Items.Entries)
        {
            if (entry.ActionId is { } id && !actions.Contains(id))
            {
                throw new InvalidOperationException($"The tray menu names the action '{id}', which Program.cs does not declare; declare it with spar.Action(\"{id}\", …), or give the item its own handler.");
            }
        }
    }

    private string LabelOf(TrayEntry entry) =>
        entry.ActionId is { } id && _actions.TryGet(id, out var action) ? action.Label : entry.Label;

    private void CheckItem(string itemId)
    {
        ArgumentNullException.ThrowIfNull(itemId);
        if (_options?.Items.Entries.Any(entry => entry.Id == itemId) != true)
        {
            throw new ArgumentException($"The tray menu has no item '{itemId}'; give ITray an id from spar.Tray's menu.", nameof(itemId));
        }
    }

    private void Changed()
    {
        if (Volatile.Read(ref _shown) == 1)
        {
            _native!.Update();
        }
    }

    private void RunBuiltIn(TrayAction action)
    {
        try
        {
            var main = _services.GetRequiredService<IWindows>().Main;
            if (action == TrayAction.ShowWindow)
            {
                main.Focus();
                return;
            }

            _ = QuitAsync(main);
        }
        catch (InvalidOperationException exception)
        {
            _log?.LogWarning(exception, "The tray's {Action} found no main window", action);
        }
    }

    private async Task QuitAsync(IAppWindow main)
    {
        try
        {
            await main.CloseAsync();
        }
        catch (Exception exception)
        {
            _log?.LogError(exception, "The tray's Quit failed");
        }
    }

    private async Task RunLoggedAsync(SparAction action)
    {
        try
        {
            // No call to cancel it: a tray choice runs to its end.
            await SparActions.RunAsync(action, _services, CancellationToken.None);
        }
        catch (Exception exception)
        {
            _log?.LogError(exception, "The tray item '{Id}' failed", action.Id);
        }
    }
}
