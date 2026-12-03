using Spar.Testing;

namespace Spar.WindowTests;

/// <summary>
/// Upgrades and downgrades on WindowHost's Production executable (decision "M4a's decide-first questions", item 7):
/// the first start records its version, 1.2.0, in the data root's <c>app-version.json</c>; data a newer version left
/// shows the start-up message and exits 12; an upgrade hook that fails does the same with exit code 11 and records
/// nothing, so the next start upgrades.
/// </summary>
[Trait("Surface", "BlackBox")]
public sealed class UpgradeBlackBoxTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_newer_versions_data_shows_the_start_up_message_and_exits_12()
    {
        WindowSupport.SkipUnlessBlackBox();
        await using var first = await SparBlackBox.LaunchAsync(Projects.WindowHost, cancellationToken: Token);
        Assert.Equal(0, await first.CloseAsync(Token));
        Assert.Equal("""{"version":"1.2.0"}""", Record(first));

        var newer = """{"version":"9.0.0"}""";
        File.WriteAllText(RecordPath(first), newer);
        await using var second = await SparBlackBox.LaunchAsync(Projects.WindowHost, o =>
        {
            o.DataRoot = first.DataRoot;
            o.WaitForReady = false;
        }, Token);

        var dialog = await second.WaitForDialogAsync(TimeSpan.FromSeconds(15), Token);
        Assert.Contains(dialog.Texts, text => text.Contains("last used by version 9.0.0, newer than this version, 1.2.0", StringComparison.Ordinal));
        await dialog.PressAsync("Close");

        Assert.Equal(12, await second.WaitForExitAsync(Token));
        Assert.Contains("Start-up problem NewerData", second.StandardError, StringComparison.Ordinal);
        Assert.Equal(newer, Record(first));
    }

    [Fact]
    public async Task A_failed_upgrade_exits_11_and_the_next_start_upgrades()
    {
        WindowSupport.SkipUnlessBlackBox();
        await using var first = await SparBlackBox.LaunchAsync(Projects.WindowHost, cancellationToken: Token);
        Assert.Equal(0, await first.CloseAsync(Token));

        var older = """{"version":"0.9.0"}""";
        File.WriteAllText(RecordPath(first), older);
        await using (var failing = await SparBlackBox.LaunchAsync(Projects.WindowHost, o =>
        {
            o.DataRoot = first.DataRoot;
            o.WaitForReady = false;
            o.Arguments.Add("--fail-upgrade");
        }, Token))
        {
            var dialog = await failing.WaitForDialogAsync(TimeSpan.FromSeconds(15), Token);
            Assert.Contains(dialog.Texts, text => text.Contains("The test asked the upgrade to fail.", StringComparison.Ordinal));
            await dialog.PressAsync("Close");

            Assert.Equal(11, await failing.WaitForExitAsync(Token));
            Assert.Equal(older, Record(first));
        }

        await using var upgraded = await SparBlackBox.LaunchAsync(Projects.WindowHost, o => o.DataRoot = first.DataRoot, Token);
        Assert.Equal("""{"version":"1.2.0"}""", Record(first));
        Assert.Equal(0, await upgraded.CloseAsync(Token));
        Assert.Contains("Upgrade from 0.9.0 to 1.2.0 done in ", File.ReadAllText(first.LogFile), StringComparison.Ordinal);
    }

    private static string RecordPath(SparBlackBoxApp app) => Path.Combine(app.AppFolder, "app-version.json");

    /// <summary>The record without its line breaks and indentation, as one line of JSON.</summary>
    private static string Record(SparBlackBoxApp app) =>
        string.Concat(File.ReadAllText(RecordPath(app)).Where(c => !char.IsWhiteSpace(c)));
}
