using Spar.TrayIcons;

namespace Spar.Testing;

/// <summary>
/// The app's notification-area icon under the test host (<c>app.Tray</c>): no icon reaches the machine's notification
/// area, so a test leaves no entry behind. It shows what the app's tray would (its icon, tooltip and menu as the user
/// sees them, with <see cref="ITray"/>'s changes), and a test clicks it or chooses an item as a person would.
/// </summary>
public sealed class SparTestTray : INativeTray
{
    private SparTray? _tray;
    private int _updates;

    internal SparTestTray()
    {
    }

    /// <summary>Whether the icon is shown: from the app's start, when it declares a tray, to its end.</summary>
    public bool IsShown { get; private set; }

    /// <summary>The icon's PNG, as the build embedded it; empty while no icon is shown.</summary>
    public ReadOnlyMemory<byte> Icon => _tray?.Icon ?? ReadOnlyMemory<byte>.Empty;

    /// <summary>The tooltip now.</summary>
    public string Tooltip => _tray?.Tooltip ?? "";

    /// <summary>The menu as the user would see it opened now.</summary>
    public IReadOnlyList<SparMenuItem> Items => _tray is null ? [] : [.. _tray.Menu().Select(item => new SparMenuItem(item))];

    /// <summary>How many times the app changed the tooltip or an item's state while the icon was shown.</summary>
    public int Updates => Volatile.Read(ref _updates);

    /// <summary>Whether the desktop has a tray: true unless the test called <see cref="Unavailable"/>.</summary>
    public bool IsAvailable { get; private set; } = true;

    /// <summary>The desktop has no tray, as GNOME without its extension: <c>ITray.IsAvailable</c> is false, so <c>CloseToTray</c> minimizes.</summary>
    public SparTestTray Unavailable()
    {
        IsAvailable = false;
        return this;
    }

    /// <summary>A click on the icon: runs what <c>OnActivate</c> declared.</summary>
    public void Click() => Shown().Activate();

    /// <summary>Chooses the item with this label in the icon's menu, as a click on it would; a disabled one or a missing one throws.</summary>
    public void Choose(string label)
    {
        ArgumentNullException.ThrowIfNull(label);
        var tray = Shown();
        var item = tray.Menu().FirstOrDefault(candidate => candidate.Label == label && !candidate.IsSeparator)
            ?? throw new InvalidOperationException($"The tray menu has no item \"{label}\"; it has {string.Join(", ", Items.Where(i => !i.IsSeparator).Select(i => $"\"{i.Label}\""))}.");
        if (!item.Enabled)
        {
            throw new InvalidOperationException($"The tray item \"{label}\" is disabled: a person could not choose it.");
        }

        tray.Choose(item.Id);
    }

    bool INativeTray.IsAvailable => IsAvailable;

    void INativeTray.Show(SparTray tray)
    {
        _tray = tray;
        IsShown = true;
    }

    void INativeTray.Update() => Interlocked.Increment(ref _updates);

    void INativeTray.Remove() => IsShown = false;

    private SparTray Shown() => IsShown && _tray is { } tray
        ? tray
        : throw new InvalidOperationException("The app shows no tray icon: declare one in Program.cs with spar.Tray(…), and start the app.");
}
