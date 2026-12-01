using System.Text;
using Spar.Machine;

namespace Spar.Tests.Machine;

/// <summary>
/// The shared part of M3f's power and session events, keeping awake and network status (decision "M3f's decide-first
/// questions", items 6 and 7): the hub hands each event to every watcher and page in order and raises the session end
/// once; keeping awake checks its reason and takes the host's hold; the network status follows its monitor's reports and
/// yields only real changes, after its wait.
/// </summary>
public sealed class SystemServicesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_watcher_gets_every_event_in_order_and_a_page_listener_too()
    {
        var hub = new SystemEventHub(TimeProvider.System);
        var heard = new List<string>();
        using var listening = hub.Listen(systemEvent => heard.Add(SystemEventHub.PageName(systemEvent)));
        await using var first = hub.Watch(Token).GetAsyncEnumerator(Token);
        await using var second = hub.Watch(Token).GetAsyncEnumerator(Token);
        var firstNext = first.MoveNextAsync();
        var secondNext = second.MoveNextAsync();

        hub.Raise(new SystemEvent.Suspending());
        hub.Raise(new SystemEvent.Resumed());

        Assert.True(await firstNext);
        Assert.IsType<SystemEvent.Suspending>(first.Current);
        Assert.True(await first.MoveNextAsync());
        Assert.IsType<SystemEvent.Resumed>(first.Current);
        Assert.True(await secondNext);
        Assert.IsType<SystemEvent.Suspending>(second.Current);
        Assert.Equal(["suspending", "resumed"], heard);
    }

    [Fact]
    public async Task The_session_end_is_raised_once_with_its_deadline()
    {
        var hub = new SystemEventHub(TimeProvider.System);
        await using var watch = hub.Watch(Token).GetAsyncEnumerator(Token);
        var next = watch.MoveNextAsync();
        var before = DateTimeOffset.UtcNow;

        hub.SessionEnding(TimeSpan.FromSeconds(4));
        hub.SessionEnding(TimeSpan.FromSeconds(4));
        hub.Raise(new SystemEvent.Locked());

        Assert.True(await next);
        var ending = Assert.IsType<SystemEvent.SessionEnding>(watch.Current);
        Assert.InRange(ending.Deadline, before.AddSeconds(4), DateTimeOffset.UtcNow.AddSeconds(4));
        Assert.True(await watch.MoveNextAsync());
        Assert.IsType<SystemEvent.Locked>(watch.Current);
    }

    [Fact]
    public async Task A_watcher_that_falls_behind_loses_the_oldest_and_one_that_ends_is_no_longer_fed()
    {
        var hub = new SystemEventHub(TimeProvider.System);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var watch = hub.Watch(cancel.Token).GetAsyncEnumerator(cancel.Token);
        var next = watch.MoveNextAsync();
        hub.Raise(new SystemEvent.Locked());
        Assert.True(await next);

        for (var n = 0; n < 70; n++)
        {
            hub.Raise(n % 2 == 0 ? new SystemEvent.Unlocked() : new SystemEvent.Locked());
        }

        var kept = 0;
        while (kept < 64 && await watch.MoveNextAsync())
        {
            kept++;
        }

        // The 64 kept are the newest: the last of the 70 is a Locked.
        Assert.Equal(64, kept);
        Assert.IsType<SystemEvent.Locked>(watch.Current);

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await watch.MoveNextAsync());
        await watch.DisposeAsync();
        hub.Raise(new SystemEvent.Suspending());
    }

    [Fact]
    public void The_page_hears_each_event_by_its_SDK_name()
    {
        string Payload(SystemEvent systemEvent) => Encoding.UTF8.GetString(SystemEventHub.PagePayload(systemEvent).Span);

        Assert.Equal("""{"event":"suspending"}""", Payload(new SystemEvent.Suspending()));
        Assert.Equal("""{"event":"resumed"}""", Payload(new SystemEvent.Resumed()));
        Assert.Equal("""{"event":"locked"}""", Payload(new SystemEvent.Locked()));
        Assert.Equal("""{"event":"unlocked"}""", Payload(new SystemEvent.Unlocked()));
        Assert.Equal("""{"event":"sessionEnding"}""", Payload(new SystemEvent.SessionEnding(DateTimeOffset.UnixEpoch)));
    }

    [Fact]
    public void A_page_listener_that_is_disposed_hears_nothing_more()
    {
        var hub = new SystemEventHub(TimeProvider.System);
        var heard = 0;
        var listening = hub.Listen(_ => heard++);

        hub.Raise(new SystemEvent.Locked());
        listening.Dispose();
        hub.Raise(new SystemEvent.Unlocked());

        Assert.Equal(1, heard);
    }

    [Fact]
    public void Keeping_awake_checks_its_reason_and_takes_the_hosts_hold()
    {
        var native = new RecordingPower();
        var power = new SparPower(native);

        using (power.KeepAwake("Copying tables"))
        {
            Assert.Equal(["Copying tables"], native.Held);
        }

        Assert.Empty(native.Held);
        Assert.Throws<ArgumentException>(() => power.KeepAwake(" "));
        Assert.Throws<ArgumentNullException>(() => power.KeepAwake(null!));
        Assert.Throws<ArgumentException>(() => power.KeepAwake(new string('x', SparPower.MaxReasonLength + 1)));
        using var none = new SparPower(native: null).KeepAwake("No host");
    }

    [Fact]
    public async Task The_network_status_yields_a_change_once_after_its_wait_and_never_the_same_status()
    {
        var status = new SparNetworkStatus(TimeProvider.System, TimeSpan.FromMilliseconds(200));
        Assert.Equal(new NetworkStatus(IsAvailable: true, IsMetered: false), status.Current);
        await using var watch = status.Watch(Token).GetAsyncEnumerator(Token);
        var next = watch.MoveNextAsync();
        await Task.Delay(50, Token);

        // A flap within the wait folds into one change; the status after it is what is yielded.
        var reported = DateTimeOffset.UtcNow;
        status.Report(new NetworkStatus(false, false));
        status.Report(new NetworkStatus(true, false));
        status.Report(new NetworkStatus(false, true));

        Assert.True(await next.AsTask().WaitAsync(TimeSpan.FromSeconds(10), Token));
        Assert.True(DateTimeOffset.UtcNow - reported >= TimeSpan.FromMilliseconds(190));
        Assert.Equal(new NetworkStatus(false, true), watch.Current);
        Assert.Equal(new NetworkStatus(false, true), status.Current);

        // The same status again is no change; a real one is.
        var after = watch.MoveNextAsync();
        status.Report(new NetworkStatus(false, true));
        await Task.Delay(400, Token);
        Assert.False(after.IsCompleted);
        status.Report(new NetworkStatus(true, false));
        Assert.True(await after.AsTask().WaitAsync(TimeSpan.FromSeconds(10), Token));
        Assert.Equal(new NetworkStatus(true, false), watch.Current);
    }

    [Fact]
    public async Task A_network_watch_that_is_cancelled_ends_and_is_no_longer_told()
    {
        var status = new SparNetworkStatus(TimeProvider.System, TimeSpan.FromMilliseconds(10));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var watch = status.Watch(cancel.Token).GetAsyncEnumerator(cancel.Token);
        var next = watch.MoveNextAsync();

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await next);
        await watch.DisposeAsync();
        status.Report(new NetworkStatus(false, false));
        Assert.Equal(new NetworkStatus(false, false), status.Current);
    }

    private sealed class RecordingPower : INativePower
    {
        public List<string> Held { get; } = [];

        public IDisposable Hold(string reason)
        {
            Held.Add(reason);
            return new Release(() => Held.Remove(reason));
        }

        private sealed class Release(Action release) : IDisposable
        {
            public void Dispose() => release();
        }
    }
}
