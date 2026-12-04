using Microsoft.Extensions.DependencyInjection;
using Spar.Upgrades;

namespace Spar.Tests.Upgrades;

/// <summary>
/// The data root's version record (decision "M4a's decide-first questions", item 7): new data records the version, an
/// older version's data runs the app's hook once and then records, a newer version's data is refused (exit code 12)
/// unless the app allows a downgrade, a hook that fails is exit code 11 with nothing recorded, and a record that cannot be
/// read is set aside.
/// </summary>
public sealed class AppUpgradeTests : IDisposable
{
    private readonly string _root = Path.Combine(TestFolders.Artifacts(), "upgrade-tests", Guid.NewGuid().ToString("N"));
    private readonly List<string> _info = [];
    private readonly List<string> _warnings = [];
    private readonly List<(AppVersion From, AppVersion To)> _upgrades = [];

    private string Record => Path.Combine(_root, AppUpgrade.FileName);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void New_data_records_the_version_and_runs_no_hook()
    {
        var upgrade = Check("1.2.0");

        Assert.Null(upgrade.Refusal);
        Assert.False(upgrade.Due);
        Assert.Null(upgrade.Complete(Services()));

        Assert.Empty(_upgrades);
        Assert.Equal("1.2.0", Recorded());
    }

    [Fact]
    public void An_older_versions_data_runs_the_hook_once_then_records_the_new_version()
    {
        Seed("""{"version":"1.0.0"}""");

        var upgrade = Check("1.2.0");
        Assert.True(upgrade.Due);
        Assert.Null(upgrade.Complete(Services()));

        Assert.Equal([(AppVersion.Parse("1.0.0"), AppVersion.Parse("1.2.0"))], _upgrades);
        Assert.Equal("1.2.0", Recorded());
        Assert.Contains(_info, line => line.StartsWith("Upgrade from 1.0.0 to 1.2.0 done in ", StringComparison.Ordinal));

        // The next start of the same version runs nothing.
        var again = Check("1.2.0");
        Assert.False(again.Due);
        Assert.Null(again.Complete(Services()));
        Assert.Single(_upgrades);
    }

    [Fact]
    public void The_hook_gets_a_scope_of_its_own_from_the_apps_services()
    {
        Seed("""{"version":"1.0.0"}""");
        var services = new ServiceCollection().AddScoped<Marker>().BuildServiceProvider(validateScopes: true);
        Marker? seen = null;

        var upgrade = AppUpgrade.Check(_root, "1.2.0", (_, _, provider) =>
        {
            seen = provider.GetRequiredService<Marker>();
            return ValueTask.CompletedTask;
        }, allowDowngrade: false, _info.Add, _warnings.Add);

        Assert.Null(upgrade.Complete(services));
        Assert.NotNull(seen);
        Assert.True(seen.Disposed, "the hook's scope is disposed when the hook returns");
    }

    [Fact]
    public void An_older_versions_data_without_a_hook_records_the_new_version()
    {
        Seed("""{"version":"1.0.0"}""");

        var upgrade = AppUpgrade.Check(_root, "1.2.0", hook: null, allowDowngrade: false, _info.Add, _warnings.Add);

        Assert.False(upgrade.Due);
        Assert.Null(upgrade.Complete(Services()));
        Assert.Equal("1.2.0", Recorded());
    }

    [Fact]
    public void A_hook_that_fails_is_exit_code_11_and_records_nothing()
    {
        Seed("""{"version":"1.0.0"}""");

        var upgrade = AppUpgrade.Check(_root, "1.2.0", async (_, _, _) =>
        {
            await Task.Yield();
            throw new InvalidOperationException("The schema change failed.");
        }, allowDowngrade: false, _info.Add, _warnings.Add);
        var problem = upgrade.Complete(Services());

        Assert.NotNull(problem);
        Assert.Equal(StartupProblemKind.UpgradeFailed, problem.Kind);
        Assert.Equal(11, problem.ExitCode);
        Assert.Equal(("1.0.0", "1.2.0"), (problem.Found, problem.Required));
        Assert.Contains("The schema change failed.", problem.Details, StringComparison.Ordinal);
        Assert.Equal("1.0.0", Recorded());

        // So the next start runs it again.
        Assert.True(Check("1.2.0").Due);
    }

    [Fact]
    public void A_newer_versions_data_is_exit_code_12_and_is_left_alone()
    {
        Seed("""{"version":"2.0.0"}""");

        var upgrade = Check("1.2.0");

        Assert.NotNull(upgrade.Refusal);
        Assert.Equal(StartupProblemKind.NewerData, upgrade.Refusal.Kind);
        Assert.Equal(12, upgrade.Refusal.ExitCode);
        Assert.Equal("2.0.0", upgrade.Refusal.Found);
        Assert.Contains("version 2.0.0, newer than this version, 1.2.0", upgrade.Refusal.Details, StringComparison.Ordinal);
        Assert.Equal("""{"version":"2.0.0"}""", File.ReadAllText(Record));
    }

    [Fact]
    public void An_allowed_downgrade_starts_and_keeps_the_newer_record()
    {
        Seed("""{"version":"2.0.0"}""");

        var upgrade = AppUpgrade.Check(_root, "1.2.0", Hook, allowDowngrade: true, _info.Add, _warnings.Add);

        Assert.Null(upgrade.Refusal);
        Assert.False(upgrade.Due);
        Assert.Null(upgrade.Complete(Services()));
        Assert.Empty(_upgrades);
        Assert.Equal("2.0.0", Recorded());
    }

    [Fact]
    public void A_prerelease_moving_to_its_release_is_an_upgrade()
    {
        Seed("""{"version":"2.0.0-rc.1"}""");

        Assert.True(Check("2.0.0").Due);
        Assert.NotNull(Check("2.0.0-beta.4").Refusal);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"version":"v1"}""")]
    [InlineData("""{"version":1}""")]
    [InlineData("""{"other":"1.0.0"}""")]
    [InlineData("""["1.0.0"]""")]
    [InlineData("""{"version":"1.0.0"} trailing""")]
    public void A_record_that_cannot_be_read_is_set_aside_and_the_data_counts_as_new(string content)
    {
        Seed(content);

        var upgrade = Check("1.2.0");

        Assert.Null(upgrade.Refusal);
        Assert.False(upgrade.Due);
        var aside = Assert.Single(Directory.GetFiles(_root, AppUpgrade.FileName + ".unreadable-*"));
        Assert.Equal(content, File.ReadAllText(aside));
        Assert.Contains(_warnings, line => line.Contains("set aside", StringComparison.Ordinal));

        Assert.Null(upgrade.Complete(Services()));
        Assert.Equal("1.2.0", Recorded());
    }

    [Fact]
    public void Unknown_properties_in_the_record_are_skipped()
    {
        Seed("""{"written":{"by":["x"]},"version":"1.0.0","note":null}""");

        Assert.True(Check("1.2.0").Due);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1.0.0.0.0")]
    [InlineData(null)]
    public void An_app_version_spar_cannot_compare_checks_and_records_nothing(string? appVersion)
    {
        Seed("""{"version":"9.0.0"}""");

        var upgrade = Check(appVersion);

        Assert.Null(upgrade.Refusal);
        Assert.False(upgrade.Due);
        Assert.Null(upgrade.Complete(Services()));
        Assert.Equal("9.0.0", Recorded());
        Assert.Contains(_warnings, line => line.Contains("not one Spar can compare", StringComparison.Ordinal));
    }

    [Fact]
    public void The_record_is_replaced_whole()
    {
        AppUpgrade.Write(Record, AppVersion.Parse("1.0.0"), _warnings.Add);
        AppUpgrade.Write(Record, AppVersion.Parse("1.10.0-rc.2"), _warnings.Add);

        Assert.Equal("1.10.0-rc.2", Recorded());
        Assert.Equal([AppUpgrade.FileName], Directory.GetFiles(_root).Select(Path.GetFileName));
        Assert.Empty(_warnings);
    }

    private AppUpgrade Check(string? appVersion) =>
        AppUpgrade.Check(_root, appVersion, Hook, allowDowngrade: false, _info.Add, _warnings.Add);

    private ValueTask Hook(AppVersion from, AppVersion to, IServiceProvider services)
    {
        _upgrades.Add((from, to));
        return ValueTask.CompletedTask;
    }

    private static ServiceProvider Services() => new ServiceCollection().BuildServiceProvider();

    private void Seed(string content)
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Record, content);
    }

    private string? Recorded() => AppUpgrade.Read(Record, _warnings.Add)?.ToString();

    private sealed class Marker : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }
}
