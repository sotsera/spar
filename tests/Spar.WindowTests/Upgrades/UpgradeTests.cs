using Microsoft.Extensions.DependencyInjection;
using Spar.Testing;
using Spar.Upgrades;

namespace Spar.WindowTests;

/// <summary>
/// Upgrades in the test host (decision "M4a's decide-first questions", item 7), on WindowHost, whose
/// <c>Program.cs</c> declares an upgrade hook and whose project's <c>Version</c> is 1.2.0: a test seeds the version
/// that last used the data with <see cref="SparTestOptions.DataVersion"/>, and the app starts as it would on that data.
/// </summary>
public sealed class UpgradeTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task New_data_records_the_apps_version_and_runs_no_upgrade()
    {
        await using var app = await SparTestApp.StartAsync<Program>(cancellationToken: Token);

        Assert.DoesNotContain(Activity(app).Events, e => e.StartsWith("note upgrade", StringComparison.Ordinal));
        Assert.Equal("1.2.0", Recorded(app));
    }

    [Fact]
    public async Task An_older_versions_data_runs_the_apps_upgrade_before_the_app_starts()
    {
        await using var app = await SparTestApp.StartAsync<Program>(o => o.DataVersion = "1.0.0-rc.2", Token);

        Assert.Contains("note upgrade 1.0.0-rc.2 to 1.2.0", Activity(app).Events);
        Assert.Equal("1.2.0", Recorded(app));
    }

    [Fact]
    public async Task A_failed_upgrade_stops_the_start_with_exit_code_11()
    {
        var failed = await Assert.ThrowsAsync<SparStartupException>(() => SparTestApp.StartAsync<Program>(o =>
        {
            o.DataVersion = "1.0.0";
            o.Arguments.Add("--fail-upgrade");
        }, Token));

        Assert.Equal(StartupProblemKind.UpgradeFailed, failed.Problem.Kind);
        Assert.Equal(11, failed.ExitCode);
        Assert.Contains("The test asked the upgrade to fail.", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_newer_versions_data_stops_the_start_with_exit_code_12()
    {
        var refused = await Assert.ThrowsAsync<SparStartupException>(() =>
            SparTestApp.StartAsync<Program>(o => o.DataVersion = "1.3.0", Token));

        Assert.Equal(StartupProblemKind.NewerData, refused.Problem.Kind);
        Assert.Equal(12, refused.ExitCode);
        Assert.Equal("1.3.0", refused.Problem.Found);
    }

    private static WindowHost.Activity Activity(SparTestApp app) => app.Services.GetRequiredService<WindowHost.Activity>();

    private static string? Recorded(SparTestApp app)
    {
        var folders = app.Services.GetRequiredService<SparFolders>();
        return AppUpgrade.Read(Path.Combine(folders.DataRoot, AppUpgrade.FileName), _ => { })?.ToString();
    }
}
