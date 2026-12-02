using Microsoft.Extensions.DependencyInjection;
using Spar.Testing;
using static Spar.Testing.SparAssertions;

namespace Spar.WindowTests;

/// <summary>
/// The taskbar in the app's real window, on both hosts (decision "M3f's decide-first questions", items 3, 5 and 11): the
/// page's <c>taskbar</c> acts on its own window, <c>ITaskbar</c> in a command on the calling window, and
/// <c>IAppWindow.Taskbar</c> on the one chosen, all kept by the test host's fake (test windows have no taskbar button);
/// the page hears whether its window can show them as it opens.
/// </summary>
[Trait("Surface", "Window")]
public sealed class TaskbarWindowTests
{
    [Fact]
    public async Task The_pages_taskbar_acts_on_its_window_and_hears_that_it_is_available()
    {
        await using var host = await HostPage.OpenAsync();

        await host.ClickAsync("Show progress");

        await Expect(host.Page.Locator("#taskbar-status")).ToHaveTextAsync("Taskbar: progress shown, available");

        // The page's setProgress and setBadge answer nothing, and its status shows once both are sent: the host may not
        // have both yet (in CI the badge had arrived and the progress not).
        var expected = new SparTestTaskbarState(0.4, null, 3, null);
        await Waits.UntilAsync(() => host.App.Taskbar.Of("main") == expected, TimeSpan.FromSeconds(5), "the progress and the badge");
        Assert.Equal(expected, host.App.Taskbar.Of("main"));
        host.AssertClean();
    }

    [Fact]
    public async Task A_command_acts_on_its_calling_window_and_IAppWindow_on_the_one_chosen()
    {
        await using var host = await HostPage.OpenAsync();

        await host.ClickAsync("Pause on the taskbar");
        await Expect(host.Page.Locator("#taskbar-status")).ToHaveTextAsync("Taskbar: paused from C#");
        var paused = host.App.Taskbar.Of("main");
        host.App.Services.GetRequiredService<IWindows>().Main.Taskbar.SetProgressState(TaskbarProgress.Error);

        Assert.Equal(new SparTestTaskbarState(0.6, TaskbarProgress.Paused, 4, null), paused);
        Assert.Equal(TaskbarProgress.Error, host.App.Taskbar.Of("main").State);
        Assert.Equal("main: progress failed at 60 %, badge 4", host.App.Taskbar.Changes[^1]);
        host.AssertClean();
    }

    [Fact]
    public async Task A_page_hears_unavailable_when_the_test_says_its_window_cannot_show_them()
    {
        await using var host = await HostPage.OpenAsync();
        host.App.Taskbar.IsAvailable = false;
        await host.Page.ReloadAsync();

        await host.ClickAsync("Show progress");

        await Expect(host.Page.Locator("#taskbar-status")).ToHaveTextAsync("Taskbar: progress shown, unavailable");
    }
}
