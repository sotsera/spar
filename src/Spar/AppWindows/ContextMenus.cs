using System.Text.Json;
using Spar.Files;
using Spar.Runtime;

namespace Spar.AppWindows;

/// <summary>
/// One item of a native context menu (decision "M3e's decide-first questions", item 5): an item with its id, label,
/// shortcut text, enabled and checked state; a separator; or a submenu, one level deep, with its own items.
/// </summary>
internal sealed record MenuItem(string Id, string Label, string? Shortcut, bool Enabled, bool Checked, IReadOnlyList<MenuItem>? Items)
{
    public static MenuItem Separator { get; } = new("", "", null, Enabled: false, Checked: false, Items: null);

    public bool IsSeparator => Id.Length == 0 && Label.Length == 0;
}

/// <summary>
/// A window's native context menus: <c>TrackPopupMenuEx</c> on Windows, a <c>GtkPopoverMenu</c> on Linux (decision "The
/// menus and tray design, from the menus-tray spike", items 4 and 5), or a test's own presenter. Shows the items at a
/// point of the page in CSS pixels, and answers the chosen item's id, or null when nothing was chosen. Callable from
/// any thread; one menu at a time per window, a second request answering null at once.
/// </summary>
internal interface IContextMenus
{
    Task<string?> ShowAsync(double x, double y, IReadOnlyList<MenuItem> items, CancellationToken cancellationToken);
}

/// <summary>
/// The page's context menus, under the host contract <c>spar</c> (<c>menus.show</c> from <c>@spar/app/sdk</c>):
/// <c>showMenu</c>, <c>{"x":…,"y":…,"items":[…]}</c>, each item <c>{"id","label","shortcut","enabled","checked"}</c>,
/// <c>{"separator":true}</c>, or <c>{"label","items":[…]}</c> for a submenu, answers <c>{"id":"…"}</c> once the menu
/// closes on a chosen item, or the declared error <c>dismissed</c> when nothing was chosen. A host without native menus
/// (loopback in a browser) answers <c>dismissed</c> at once. The page runs the chosen item itself.
/// </summary>
internal static class MenuCommands
{
    public const string Show = "showMenu";

    /// <summary>The most items a menu holds, separators and submenus' items included.</summary>
    public const int MaxItems = 500;

    /// <summary>The longest label or shortcut text, in UTF-16 code units.</summary>
    public const int MaxLabelLength = 256;

    /// <summary>The longest item id.</summary>
    public const int MaxIdLength = 64;

    public static bool Handles(string command) => command is Show;

    public static async ValueTask<SparOutcome> InvokeAsync(HostWindow? window, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        if (!TryRead(payload, out var x, out var y, out var items, out var problem))
        {
            return SparOutcome.FromFailure(SparFailure.InvalidRequest(problem));
        }

        if (window?.Menus is not { } menus)
        {
            return Dismissed();
        }

        var chosen = await menus.ShowAsync(x, y, items, cancellationToken);
        return chosen is null ? Dismissed() : Chosen(chosen);
    }

    private static SparOutcome Dismissed() => WindowCommands.Declared("dismissed", reason: null);

    private static SparOutcome Chosen(string id)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("id"u8, id);
            writer.WriteEndObject();
        }

        return SparOutcome.FromValue(buffer.WrittenMemory);
    }

    /// <summary>
    /// The request: finite <c>x</c> and <c>y</c>, and a non-empty list of items whose ids are unique, at most
    /// <see cref="MaxItems"/> in all, with submenus one level deep.
    /// </summary>
    internal static bool TryRead(ReadOnlyMemory<byte> payload, out double x, out double y, out IReadOnlyList<MenuItem> items, out string problem)
    {
        x = 0;
        y = 0;
        items = [];
        problem = Show + " takes {\"x\":…,\"y\":…,\"items\":[…]}.";
        try
        {
            using var document = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 8 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryNumber(root, "x"u8, out x)
                || !TryNumber(root, "y"u8, out y)
                || !root.TryGetProperty("items"u8, out var list) || list.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            var count = 0;
            if (!TryReadItems(list, depth: 0, ids, ref count, out var read, ref problem))
            {
                return false;
            }

            if (read.Count == 0)
            {
                problem = "A menu needs at least one item.";
                return false;
            }

            items = read;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>A finite number, which a property of another kind is not.</summary>
    private static bool TryNumber(JsonElement root, ReadOnlySpan<byte> name, out double value)
    {
        value = 0;
        return root.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.Number
            && property.TryGetDouble(out value)
            && double.IsFinite(value);
    }

    private static bool TryReadItems(JsonElement list, int depth, HashSet<string> ids, ref int count, out List<MenuItem> items, ref string problem)
    {
        items = [];
        foreach (var element in list.EnumerateArray())
        {
            if (++count > MaxItems)
            {
                problem = $"A menu holds at most {MaxItems} items.";
                return false;
            }

            if (element.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (element.TryGetProperty("separator"u8, out var separator) && separator.ValueKind == JsonValueKind.True)
            {
                items.Add(MenuItem.Separator);
                continue;
            }

            if (!TryString(element, "label"u8, MaxLabelLength, required: true, out var label, ref problem) || label!.Length == 0)
            {
                problem = problem.Length > 0 && problem.StartsWith("A label", StringComparison.Ordinal) ? problem : "Every menu item has a label.";
                return false;
            }

            var enabled = !element.TryGetProperty("enabled"u8, out var enabledValue) || enabledValue.ValueKind != JsonValueKind.False;
            if (element.TryGetProperty("items"u8, out var submenu))
            {
                if (depth > 0)
                {
                    problem = "A submenu holds items, not another submenu.";
                    return false;
                }

                if (submenu.ValueKind != JsonValueKind.Array || !TryReadItems(submenu, depth + 1, ids, ref count, out var children, ref problem))
                {
                    return false;
                }

                items.Add(new MenuItem($"submenu-{count}", label, null, enabled, Checked: false, children));
                continue;
            }

            if (!TryString(element, "id"u8, MaxIdLength, required: true, out var id, ref problem) || !ids.Add(id!))
            {
                problem = $"Every menu item has an id of its own; \"{label}\" has none or one already used.";
                return false;
            }

            if (!TryString(element, "shortcut"u8, MaxLabelLength, required: false, out var shortcut, ref problem))
            {
                return false;
            }

            var isChecked = element.TryGetProperty("checked"u8, out var checkedValue) && checkedValue.ValueKind == JsonValueKind.True;
            items.Add(new MenuItem(id!, label, shortcut, enabled, isChecked, Items: null));
        }

        return true;
    }

    private static bool TryString(JsonElement element, ReadOnlySpan<byte> name, int maxLength, bool required, out string? value, ref string problem)
    {
        value = null;
        if (!element.TryGetProperty(name, out var property))
        {
            return !required;
        }

        if (property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = property.GetString()!;
        if (value.Length > maxLength)
        {
            problem = $"A label, shortcut or id is at most {maxLength} characters.";
            return false;
        }

        return true;
    }
}
