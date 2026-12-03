using System.Threading.Channels;
using Spar.AppWindows;

namespace Spar.Hosting;

/// <summary>
/// A context menu a test window's page asked for (<c>menus.show</c>): its point, its items, and the test's answer,
/// which is the chosen item's id, or nothing (<see cref="Dismiss"/>). A test window never shows a native menu, which
/// would take the person's screen; the test answers instead, as it answers a close confirmation.
/// </summary>
internal sealed class SparTestMenu(double x, double y, IReadOnlyList<MenuItem> items)
{
    private readonly TaskCompletionSource<string?> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public double X { get; } = x;

    public double Y { get; } = y;

    public IReadOnlyList<MenuItem> Items { get; } = items;

    public Task<string?> Answer => _answer.Task;

    /// <summary>Chooses the item, as a click on it would; an item that is disabled, a separator or a submenu throws.</summary>
    public void Choose(MenuItem item)
    {
        if (item.IsSeparator || item.Items is not null || !item.Enabled)
        {
            throw new InvalidOperationException($"The menu item \"{item.Label}\" cannot be chosen: it is {(item.IsSeparator ? "a separator" : item.Items is not null ? "a submenu" : "disabled")}.");
        }

        _answer.TrySetResult(item.Id);
    }

    /// <summary>Closes the menu with nothing chosen, as Escape or a click outside would.</summary>
    public void Dismiss() => _answer.TrySetResult(null);
}

/// <summary>A test window's menus: each request waits, in order, for the test to take it and answer it.</summary>
internal sealed class TestMenus : IContextMenus
{
    private readonly Channel<SparTestMenu> _shown = Channel.CreateUnbounded<SparTestMenu>();

    public async Task<string?> ShowAsync(double x, double y, IReadOnlyList<MenuItem> items, CancellationToken cancellationToken)
    {
        var menu = new SparTestMenu(x, y, items);
        await _shown.Writer.WriteAsync(menu, cancellationToken);
        try
        {
            return await menu.Answer.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            menu.Dismiss();
            return null;
        }
    }

    /// <summary>The next menu the page asks for, once it has.</summary>
    public async Task<SparTestMenu> NextAsync(CancellationToken cancellationToken) => await _shown.Reader.ReadAsync(cancellationToken);
}
