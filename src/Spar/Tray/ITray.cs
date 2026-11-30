namespace Spar;

/// <summary>
/// The notification-area icon at run time (<c>docs/app-model.md</c> 3.5), injectable: its tooltip and the state of
/// its menu's items, by the ids <c>Program.cs</c> gave them. Safe from any thread. The page reaches the tray only through
/// the app's own contracts.
/// </summary>
public interface ITray
{
    /// <summary>
    /// Whether the icon is shown: false where the app declares no tray, and where the desktop has none (GNOME without
    /// its AppIndicator extension, a session without a panel). <c>CloseToTray()</c> minimizes instead while it is false.
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>The tooltip, at most <see cref="TrayOptions.MaxTooltip"/> characters.</summary>
    void SetTooltip(string text);

    /// <summary>Shows or clears the check mark of the item with this id; an id the menu does not have throws.</summary>
    void SetChecked(string itemId, bool isChecked);

    /// <summary>Enables or disables the item with this id; a disabled item cannot be chosen.</summary>
    void SetEnabled(string itemId, bool isEnabled);
}
