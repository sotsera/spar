using Spar.AppWindows;
using Spar.Hosting;

namespace Spar.Testing;

/// <summary>An item of a context menu the page showed, as the user sees it.</summary>
public sealed class SparMenuItem
{
    internal SparMenuItem(MenuItem item)
    {
        Item = item;
        Items = item.Items?.Select(child => new SparMenuItem(child)).ToArray();
    }

    /// <summary>The label; empty for a separator.</summary>
    public string Label => Item.Label;

    /// <summary>The shortcut shown beside the label ("Ctrl+Shift+K"), or null.</summary>
    public string? Shortcut => Item.Shortcut;

    public bool IsEnabled => Item.Enabled;

    public bool IsChecked => Item.Checked;

    public bool IsSeparator => Item.IsSeparator;

    /// <summary>A submenu's items; null for any other item.</summary>
    public IReadOnlyList<SparMenuItem>? Items { get; }

    internal MenuItem Item { get; }

    public override string ToString() => IsSeparator ? "-" : Items is null ? Label : $"{Label} ▸";
}

/// <summary>
/// A context menu the page showed (<c>menus.show</c>), taken by <see cref="SparWindow.MenuAsync"/>. A window test
/// never shows a native menu, which would take the screen: the test reads the items and chooses one, or dismisses the
/// menu, as the user would. The page then runs the item chosen, or gets <c>dismissed</c>.
/// </summary>
public sealed class SparMenu
{
    private readonly SparTestMenu _menu;

    internal SparMenu(SparTestMenu menu)
    {
        _menu = menu;
        Items = menu.Items.Select(item => new SparMenuItem(item)).ToArray();
    }

    /// <summary>Where the page opened the menu, in CSS pixels of its viewport.</summary>
    public double X => _menu.X;

    /// <inheritdoc cref="X"/>
    public double Y => _menu.Y;

    public IReadOnlyList<SparMenuItem> Items { get; }

    /// <summary>
    /// Chooses the first item with this label, in a submenu too, as a click on it would. An item that is missing,
    /// disabled or in a disabled submenu throws, naming the menu's items: the user could not choose it either.
    /// </summary>
    public void Choose(string label)
    {
        ArgumentException.ThrowIfNullOrEmpty(label);
        if (Find(Items, label) is not { } item)
        {
            throw new InvalidOperationException($"The menu has no item \"{label}\" to choose; it has {Describe(Items)}.");
        }

        if (!item.IsEnabled || item.Items is not null)
        {
            throw new InvalidOperationException($"The menu item \"{label}\" cannot be chosen: it is {(item.Items is not null ? "a submenu" : "disabled")}.");
        }

        _menu.Choose(item.Item);
    }

    /// <summary>Closes the menu with nothing chosen, as Escape or a click outside it would.</summary>
    public void Dismiss() => _menu.Dismiss();

    public override string ToString() => Describe(Items);

    /// <summary>The item with the label: an enabled one first, in the menu or an enabled submenu, else any.</summary>
    private static SparMenuItem? Find(IReadOnlyList<SparMenuItem> items, string label)
    {
        SparMenuItem? disabled = null;
        foreach (var item in items)
        {
            if (item.IsSeparator)
            {
                continue;
            }

            if (item.Items is { } children)
            {
                var inside = Find(children, label);
                if (inside is { IsEnabled: true } && item.IsEnabled)
                {
                    return inside;
                }

                disabled ??= inside is null ? null : item.IsEnabled ? inside : item;
                continue;
            }

            if (item.Label == label)
            {
                if (item.IsEnabled)
                {
                    return item;
                }

                disabled ??= item;
            }
        }

        return disabled;
    }

    private static string Describe(IReadOnlyList<SparMenuItem> items) =>
        "[" + string.Join(", ", items.Select(item => item.Items is { } children ? $"{item.Label} {Describe(children)}" : item.ToString())) + "]";
}
