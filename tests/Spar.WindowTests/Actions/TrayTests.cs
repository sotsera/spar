using Microsoft.Extensions.DependencyInjection;
using Spar.Hosting;
using Spar.Testing;
using static Spar.Testing.SparAssertions;

namespace Spar.WindowTests;

/// <summary>
/// The tray and close to tray in real windows (<c>docs/app-model.md</c> 3.5; decision "M3e's decide-first questions",
/// item 8): WindowHost with <c>--tray</c> declares an icon, a tooltip, a menu (Open, its C# action, an item with a
/// handler, Quit) and <c>CloseToTray()</c>. The test host's fake tray shows nothing on the desktop: a test reads it, clicks
/// it and chooses its items. The close button hides the window, a click shows it again with the page as it was; without
/// a tray the window minimizes; Quit closes through the guards. Both hosts.
/// </summary>
[Trait("Surface", "Window")]
public sealed class TrayTests
{
    /// <summary>WindowHost's icon, a 32-pixel PNG, for the tests that build a tray of their own.</summary>
    internal const string Png = "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAYAAABzenr0AAAAgElEQVR42u3X0RGAMAgDUDZxRNd1mziBlgCW1Gvu8mvfjy3YcV7WWVsRgEE/A4BsGQDJpgAoagiA4lKA1489JYKgDveGQbgBbKKAksMZxBCQDQPARABcgKpswAasC5j9G7ZfRBJXcftjJPEctw8kEiOZxFAqMZZLLCYyq9k/t+MbdHyVIAjq0DkAAAAASUVORK5CYII=";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_tray_shows_its_menu_runs_its_items_and_ITray_changes_them()
    {
        await using var host = await OpenAsync();
        var tray = host.App.Tray;
        var service = host.App.Services.GetRequiredService<ITray>();

        Assert.True(tray.IsShown);
        Assert.True(service.IsAvailable);
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], tray.Icon.Span[..4].ToArray());
        Assert.Equal("Window host", tray.Tooltip);
        Assert.Equal(["Open", "Ping the host", "Note from the tray", "-", "Quit"], tray.Items.Select(item => item.ToString()));

        service.SetChecked("trayNote", true);
        service.SetEnabled("hostPing", false);
        service.SetTooltip("Window host: busy");
        Assert.True(tray.Items[2].IsChecked);
        Assert.False(tray.Items[1].IsEnabled);
        Assert.Equal("Window host: busy", tray.Tooltip);
        Assert.Equal(3, tray.Updates);
        Assert.Throws<InvalidOperationException>(() => tray.Choose("Ping the host"));
        Assert.Throws<ArgumentException>(() => service.SetChecked("nothing", true));

        tray.Choose("Note from the tray");
        await UntilAsync(() => host.Activity.Events.Contains("note tray"), "the item's handler ran");
        service.SetEnabled("hostPing", true);
        tray.Choose("Ping the host");
        await UntilAsync(() => host.Activity.Events.Contains("note ping"), "the C# action ran");
        host.AssertClean();
    }

    [Fact]
    public async Task The_close_button_hides_the_window_and_a_click_shows_it_with_its_page()
    {
        await using var host = await OpenAsync();
        var field = host.Page.GetByLabel("Shortcut field");
        await field.FillAsync("kept");

        var closed = await host.App.Window.CloseAsync();

        Assert.Equal(CloseOutcome.Kept, closed.Outcome);
        Assert.True((await StateAsync(host, state => state.Hidden)).Hidden);
        Assert.Empty(host.Activity.CloseRequests);

        host.App.Tray.Click();

        Assert.False((await StateAsync(host, state => !state.Hidden)).Hidden);
        await Expect(field).ToHaveValueAsync("kept");
        host.AssertClean();
    }

    [Fact]
    public async Task Without_a_tray_the_window_minimizes_and_Quit_closes_through_the_guards()
    {
        await using var host = await OpenAsync();
        host.App.Tray.Unavailable();

        var closed = await host.App.Window.CloseAsync();

        Assert.Equal(CloseOutcome.Kept, closed.Outcome);
        // Minimizing is a request to the window manager on Linux, and the test display has none: there the window stays
        // as it was, never hidden.
        var minimized = await StateAsync(host, state => state.Minimized || !OperatingSystem.IsWindows());
        Assert.Equal((OperatingSystem.IsWindows(), false), (minimized.Minimized, minimized.Hidden));
        Assert.False(host.App.Services.GetRequiredService<ITray>().IsAvailable);

        host.App.Tray.Choose("Quit");

        Assert.Equal(0, await host.App.Window.Closed.WaitAsync(TimeSpan.FromSeconds(15), Token));
        Assert.Equal(CloseReason.App, Assert.Single(host.Activity.CloseRequests).Reason);
    }

    private static Task<HostPage> OpenAsync() => HostPage.OpenAsync(options => options.Arguments.Add("--tray"));

    private static async Task<SparTestWindowState> StateAsync(HostPage host, Func<SparTestWindowState, bool> done)
    {
        var limit = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            var state = await host.App.Window.NativeStateAsync();
            if (done(state) || DateTime.UtcNow > limit)
            {
                return state;
            }

            await Task.Delay(50, Token);
        }
    }

    private static async Task UntilAsync(Func<bool> done, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < deadline, $"Timed out waiting until {what}.");
            await Task.Delay(20, Token);
        }
    }
}
