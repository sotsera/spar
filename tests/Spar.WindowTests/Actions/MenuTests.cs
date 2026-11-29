using Spar.Testing;
using static Spar.Testing.SparAssertions;

namespace Spar.WindowTests;

/// <summary>
/// Context menus in real windows (<c>docs/app-model.md</c> 6.4; decision "M3e's decide-first questions", item 5):
/// WindowHost's menu area shows a menu on a trusted right click, with two actions, a separator, a checked item, a
/// disabled item and a submenu. A window test shows no native menu: it takes the menu with <c>app.Window.MenuAsync</c>
/// and answers it, and the page runs the item chosen. The native menus themselves are checked on a real desktop (the
/// Sandbox and Xvfb tests). Both hosts.
/// </summary>
[Trait("Surface", "Window")]
public sealed class MenuTests
{
    [Fact]
    public async Task A_right_click_shows_the_items_at_the_pointer_and_runs_the_action_chosen()
    {
        await using var host = await HostPage.OpenAsync();
        var (x, y) = await AreaCentreAsync(host);

        await host.Page.Mouse.ClickAsync(x, y, button: SparMouseButton.Right);
        var menu = await host.App.Window.MenuAsync();

        Assert.Equal(x, menu.X, 1.0);
        Assert.Equal(y, menu.Y, 1.0);
        Assert.Equal("[Search, Rename, -, Wrap lines, Disabled item, More [Inside]]", menu.ToString());
        Assert.Equal(["Ctrl+K", "F2"], menu.Items.Take(2).Select(item => item.Shortcut));
        Assert.True(menu.Items[3].IsChecked);
        Assert.False(menu.Items[4].IsEnabled);
        menu.Choose("Search");
        await Expect(host.Page.GetByText("Action:")).ToHaveTextAsync("Action: search");
        await Expect(host.Page.GetByText("Menu:")).ToHaveTextAsync("Menu: chosen search");
        host.AssertClean();
    }

    [Fact]
    public async Task An_item_of_a_submenu_runs_and_a_dismissed_menu_runs_nothing()
    {
        await using var host = await HostPage.OpenAsync();
        var status = host.Page.GetByText("Menu:");

        await host.ClickAsync("Show the menu");
        var first = await host.App.Window.MenuAsync();
        Assert.Equal((40, 60), (first.X, first.Y));
        first.Choose("Inside");
        await Expect(status).ToHaveTextAsync("Menu: inside");

        await host.ClickAsync("Show the menu");
        (await host.App.Window.MenuAsync()).Dismiss();
        await Expect(status).ToHaveTextAsync("Menu: dismissed");
        await Expect(host.Page.GetByText("Action:")).ToHaveTextAsync("Action: none");
        host.AssertClean();
    }

    [Fact]
    public async Task A_disabled_item_cannot_be_chosen_and_a_checked_one_runs_its_toggle()
    {
        await using var host = await HostPage.OpenAsync();
        var status = host.Page.GetByText("Menu:");

        await host.ClickAsync("Show the menu");
        var menu = await host.App.Window.MenuAsync();
        var refused = Assert.Throws<InvalidOperationException>(() => menu.Choose("Disabled item"));
        Assert.Contains("disabled", refused.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => menu.Choose("Missing"));
        menu.Choose("Wrap lines");
        await Expect(status).ToHaveTextAsync("Menu: wrap off");

        // The next menu reads the item's state again: no longer checked.
        await host.ClickAsync("Show the menu");
        var again = await host.App.Window.MenuAsync();
        Assert.False(again.Items[3].IsChecked);
        again.Dismiss();
        await Expect(status).ToHaveTextAsync("Menu: dismissed");
        host.AssertClean();
    }

    private static async Task<(float X, float Y)> AreaCentreAsync(HostPage host)
    {
        const string Rect = "document.getElementById('menu-area').getBoundingClientRect()";
        await host.Page.GetByText("Right-click for the menu").HoverAsync();
        var x = await host.Page.EvaluateAsync<double>($"(() => {{ const r = {Rect}; return Math.round(r.x + r.width / 2); }})()");
        var y = await host.Page.EvaluateAsync<double>($"(() => {{ const r = {Rect}; return Math.round(r.y + r.height / 2); }})()");
        return ((float)x, (float)y);
    }
}
