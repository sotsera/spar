using Microsoft.Extensions.DependencyInjection;
using Spar.Testing;
using static Spar.Testing.SparAssertions;

namespace Spar.WindowTests;

/// <summary>
/// M3f's power and session events and keeping awake in the app's real window, on both hosts (decision "M3f's
/// decide-first questions", items 6 and 11): an event the test host raises reaches the page's <c>system.on</c> handlers
/// through the window's bridge and the backend's watchers; the session-end close raises <c>SessionEnding</c> with its
/// deadline before the window closes; and <c>IPower.KeepAwake</c> reaches the test host's fake, never the machine.
/// </summary>
[Trait("Surface", "Window")]
public sealed class SystemServicesWindowTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_machines_events_reach_the_page_and_the_backends_watchers()
    {
        await using var host = await HostPage.OpenAsync();
        await using var watch = host.App.Services.GetRequiredService<ISystemEvents>().Watch(Token).GetAsyncEnumerator(Token);
        var next = watch.MoveNextAsync();

        host.App.SystemEvents.Raise(new SystemEvent.Locked());
        host.App.SystemEvents.Raise(new SystemEvent.Unlocked());
        host.App.SystemEvents.Raise(new SystemEvent.Suspending());
        host.App.SystemEvents.Raise(new SystemEvent.Resumed());

        await Expect(host.Page.Locator("#system-events")).ToHaveTextAsync("System events: locked, unlocked, suspending, resumed");
        Assert.True(await next);
        Assert.IsType<SystemEvent.Locked>(watch.Current);
        Assert.True(await watch.MoveNextAsync());
        Assert.IsType<SystemEvent.Unlocked>(watch.Current);
        host.AssertClean();
    }

    [Fact]
    public async Task The_session_end_tells_the_watchers_and_the_page_before_the_window_closes()
    {
        await using var host = await HostPage.OpenAsync();
        await using var watch = host.App.Services.GetRequiredService<ISystemEvents>().Watch(Token).GetAsyncEnumerator(Token);
        var next = watch.MoveNextAsync();
        var before = DateTimeOffset.UtcNow;

        var result = await host.App.Window.CloseAsync(new() { Reason = CloseReason.SessionEnd });

        Assert.Equal(CloseOutcome.Closed, result.Outcome);
        Assert.True(await next.AsTask().WaitAsync(TimeSpan.FromSeconds(5), Token));
        var ending = Assert.IsType<SystemEvent.SessionEnding>(watch.Current);

        // The deadline is the end of the session end's 4 s, counted from its start.
        Assert.InRange(ending.Deadline, before.AddSeconds(3), DateTimeOffset.UtcNow.AddSeconds(4));
    }

    [Fact]
    public async Task Keeping_awake_is_recorded_by_the_test_host_and_released_when_the_work_ends()
    {
        await using var host = await HostPage.OpenAsync();

        await host.ClickAsync("Keep awake");
        await Expect(host.Page.Locator("#keep-awake-status")).ToHaveTextAsync("Kept awake");

        Assert.Equal(["Window host test"], host.App.Power.Taken);
        Assert.Empty(host.App.Power.Holds);
        host.AssertClean();
    }

    [Fact]
    public async Task The_network_status_is_the_tests_and_a_change_reaches_a_watcher()
    {
        await using var host = await HostPage.OpenAsync();
        var network = host.App.Services.GetRequiredService<INetworkStatus>();
        await using var watch = network.Watch(Token).GetAsyncEnumerator(Token);
        var next = watch.MoveNextAsync();

        Assert.Equal(new NetworkStatus(IsAvailable: true, IsMetered: false), network.Current);
        host.App.Network.Set(isAvailable: false);

        Assert.Equal(new NetworkStatus(false, false), network.Current);
        Assert.True(await next.AsTask().WaitAsync(TimeSpan.FromSeconds(10), Token));
        Assert.Equal(new NetworkStatus(false, false), watch.Current);
    }
}
