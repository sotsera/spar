using System.Diagnostics;
using System.Globalization;
using Spar.Testing;

namespace Spar.WindowTests;

/// <summary>
/// <c>INetworkStatus</c>'s real monitor on Linux (decision "M3f: the system-services spike's proposals", item 3): GIO's
/// network monitor in WindowHost's Production executable, which runs in the test process's network namespace
/// (<c>eng/linux-ci/network-switch.sh</c>), sees the default route removed and added back, and the app logs each change.
/// It shares the switch's collection: the switch is the whole namespace's. On Windows the connectivity hint is read at
/// start by the black-box test of the system services; losing the network there needs a networked Windows Sandbox.
/// </summary>
[Trait("Surface", "BlackBox")]
[Collection(nameof(NetworkSwitchCollection))]
public sealed class NetworkMonitorBlackBoxTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("OS", "Linux")]
    public async Task The_apps_monitor_sees_the_route_go_and_come_back()
    {
        var control = NetworkStatusTests.FindSwitch();
        WindowSupport.SkipUnlessBlackBox();
        await using var app = await SparBlackBox.LaunchAsync(Projects.WindowHost, cancellationToken: Token);
        await WaitForLineAsync(app, "Network: available.", after: 0);

        var removed = Stopwatch.GetTimestamp();
        await NetworkStatusTests.RouteAsync(control, online: false);
        var offline = await WaitForLineAsync(app, "Network: not available.", after: 0);
        var offlineAfter = Stopwatch.GetElapsedTime(removed).TotalMilliseconds;

        var added = Stopwatch.GetTimestamp();
        await NetworkStatusTests.RouteAsync(control, online: true);
        await WaitForLineAsync(app, "Network: available.", after: offline);
        var onlineAfter = Stopwatch.GetElapsedTime(added).TotalMilliseconds;

        Assert.Equal(0, await app.CloseAsync(Token));
        Results.Append("network-status.txt", string.Create(CultureInfo.InvariantCulture,
            $"black box: the app logged not available {offlineAfter:0} ms after the route's removal was asked, available {onlineAfter:0} ms after its return"));
    }

    /// <summary>Waits up to 10 s for a log line ending in <paramref name="text"/> after character <paramref name="after"/>; returns where it ends.</summary>
    private static async Task<int> WaitForLineAsync(SparBlackBoxApp app, string text, int after)
    {
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            var log = ReadLog(app);
            var at = log.IndexOf(text, Math.Min(after, log.Length), StringComparison.Ordinal);
            if (at >= 0)
            {
                return at + text.Length;
            }

            Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(10), $"The log has no '{text}' after 10 s:\n{log}");
            await Task.Delay(20, Token);
        }
    }

    private static string ReadLog(SparBlackBoxApp app)
    {
        if (!File.Exists(app.LogFile))
        {
            return "";
        }

        using var stream = new FileStream(app.LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
