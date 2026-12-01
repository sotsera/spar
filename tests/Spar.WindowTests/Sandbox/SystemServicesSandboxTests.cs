using System.Diagnostics;
using System.Runtime.Versioning;
using Spar.Hosting;
using Spar.Windows.Interop;
using Spar.Windows.SystemServices;

namespace Spar.WindowTests;

/// <summary>
/// The Windows host's real power request and connectivity hint (decision "M3f's decide-first questions", items 6, 7 and
/// 11), in Windows Sandbox's SYSTEM lane: <c>powercfg /requests</c> needs an administrator, which the developer's
/// machine never gives a test, and the guest has no network, which the hint must report.
/// </summary>
[Trait(SandboxLane.Trait, "System")]
public sealed class SystemServicesSandboxTests
{
    private const string Reason = "Spar Sandbox keep awake";

    [Fact(Explicit = true)]
    [SupportedOSPlatform("windows")]
    public void A_keep_awake_request_shows_in_powercfg_with_its_reason_and_is_gone_once_disposed()
    {
        SandboxLane.SkipUnlessGuest();
        var power = new WindowsPower(new HostLog(standardError: false));

        string held;
        using (power.Hold(Reason))
        {
            held = Requests();
        }

        var cleared = Requests();

        Assert.Contains(Reason, held, StringComparison.Ordinal);
        Assert.DoesNotContain(Reason, cleared, StringComparison.Ordinal);
        SandboxLane.Note("powercfg /requests listed the reason while held and not after the dispose");
    }

    [Fact(Explicit = true)]
    [SupportedOSPlatform("windows")]
    public unsafe void The_connectivity_hint_reports_no_network_in_the_offline_guest()
    {
        SandboxLane.SkipUnlessGuest();
        SystemNotifications.ConnectivityHint hint;
        var read = SystemNotifications.GetNetworkConnectivityHint(&hint);
        var status = new Machine.SparNetworkStatus(TimeProvider.System);
        using var monitor = WindowsNetwork.Start(status, new HostLog(standardError: false));

        Assert.Equal(0u, read);
        Assert.False(status.Current.IsAvailable, $"The offline guest's hint read as available (level {hint.Level}, cost {hint.Cost}).");
        SandboxLane.Note($"the offline guest's connectivity hint: level {hint.Level}, cost {hint.Cost}; not available");
    }

    private static string Requests()
    {
        var output = Process.RunAndCaptureText("powercfg", ["/requests"], TimeSpan.FromSeconds(30));
        Assert.Equal(0, output.ExitStatus.ExitCode);
        return output.StandardOutput;
    }
}
