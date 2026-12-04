using Spar.Testing;

namespace Spar.WindowTests;

/// <summary>
/// Black-box tests against an installed copy of the app (M4a step 9): <see cref="SparProject.InstalledVariable"/> names
/// its executable, and the fixture launches that one instead of the Production executable beside the tests. Each test
/// uses a project name of its own, so its variable never reaches another test of the process.
/// </summary>
[Trait("Surface", "BlackBox")]
public sealed class InstalledExecutableTests : IDisposable
{
    private readonly string _installed = Path.Combine(TestDataRoots.Next("installed"), "app");
    private readonly List<string> _variables = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_variable_is_named_after_the_app_and_overrides_the_executable_beside_the_tests()
    {
        var project = new SparProject("Installed probe-1", "com.example.InstalledProbe", "Probe.exe", "");
        Assert.Equal("SPAR_BLACKBOX_EXECUTABLE_INSTALLED_PROBE_1", project.InstalledVariable);
        Assert.Null(project.Installed);
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "spar-apps", "Installed probe-1", "Probe.exe"), project.ExecutablePath);

        var installed = Path.Combine(_installed, "Probe.exe");
        Set(project, installed);

        Assert.Equal(installed, project.Installed);
        Assert.Equal(installed, project.ExecutablePath);
    }

    [Fact]
    public async Task A_variable_naming_a_missing_file_is_refused_with_its_name()
    {
        WindowSupport.SkipUnlessBlackBox();
        var project = new SparProject("InstalledMissing", Projects.WindowHost.AppId, "WindowHost.exe", "");
        Set(project, Path.Combine(_installed, "WindowHost.exe"));

        var missing = await Assert.ThrowsAsync<FileNotFoundException>(() => SparBlackBox.LaunchAsync(project, cancellationToken: Token));

        Assert.StartsWith("SPAR_BLACKBOX_EXECUTABLE_INSTALLEDMISSING names ", missing.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_fixture_launches_the_installed_copy_the_variable_names()
    {
        WindowSupport.SkipUnlessBlackBox();
        var executable = Install();
        var name = Path.GetFileName(executable);
        var project = new SparProject("InstalledCopy", Projects.WindowHost.AppId, name, "");
        Set(project, executable);

        await using var app = await SparBlackBox.LaunchAsync(project, cancellationToken: Token);
        using var process = System.Diagnostics.Process.GetProcessById(app.ProcessId);
        var launched = process.MainModule?.FileName;
        Assert.Equal(0, await app.CloseAsync(Token));

        Assert.Equal(executable, launched, ignoreCase: OperatingSystem.IsWindows());
    }

    public void Dispose()
    {
        foreach (var variable in _variables)
        {
            Environment.SetEnvironmentVariable(variable, null);
        }

        if (Directory.Exists(_installed))
        {
            Directory.Delete(Path.GetDirectoryName(_installed)!, recursive: true);
        }
    }

    private void Set(SparProject project, string path)
    {
        _variables.Add(project.InstalledVariable);
        Environment.SetEnvironmentVariable(project.InstalledVariable, path);
    }

    /// <summary>WindowHost's Production executable and its folder, copied to a folder of this test's own.</summary>
    private string Install()
    {
        var source = Path.GetDirectoryName(Projects.WindowHost.ExecutablePath)!;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(_installed, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(target, File.GetUnixFileMode(file));
            }
        }

        return Path.Combine(_installed, Path.GetFileName(Projects.WindowHost.ExecutablePath));
    }
}
