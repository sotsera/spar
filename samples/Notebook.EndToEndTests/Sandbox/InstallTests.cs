using System.Runtime.Versioning;
using Microsoft.Win32;
using Spar;
using Spar.Testing;

namespace Notebook.EndToEndTests;

/// <summary>
/// The exit's proofs of M4a and M4b (plan, M4a item 10 and M4b item 10), in a Windows Sandbox of its own (the runner's
/// job <c>notebook/Install</c>, user-session lane): the Notebook's MSIX, and its MSI per user and per machine, each
/// installed at 1.0, started from the entry a user clicks, given a plain page as a Notebook before 2.0 kept one, upgraded
/// to 2.0, started again (the upgrade gives the page its front matter), checked by the black-box tests against the
/// installed executable and by the links, files and notifications that reach it (<see cref="InstalledLaunches"/>),
/// refused on a downgrade, and removed with the data root kept and its link no longer registered. The bare executable
/// runs as a standard user, in <see cref="BareExecutableTests"/>.
/// </summary>
[Trait(SparSandbox.Lane, "Install")]
[SupportedOSPlatform("windows10.0.17763")]
public sealed class InstallTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Programs => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");

    [Fact(Explicit = true)]
    public async Task The_MSIX_installs_starts_from_the_Start_menu_upgrades_refuses_a_downgrade_and_is_removed()
    {
        InstalledNotebook.TrustCertificate();
        InstalledNotebook.ResetData();
        try
        {
            await AppxAsync($"Add-AppxPackage '{InstalledNotebook.Package("1.0.0", "msix")}'", expectSuccess: true);
            await InstalledNotebook.StartAndCloseAsync(OpenFromAppsFolder, "1.0.0", Token);
            InstalledNotebook.SeedPlainPage();

            await AppxAsync($"Add-AppxPackage '{InstalledNotebook.Package("2.0.0", "msix")}'", expectSuccess: true);
            Assert.Equal("2.0.0.0", await AppxVersionAsync());
            await InstalledNotebook.StartAndCloseAsync(OpenFromAppsFolder, "2.0.0", Token);
            InstalledNotebook.AssertMigrated();

            // A packaged app is in a job of its package's, so the fixture's own job nests in it (spikes/msix-relaunch):
            // the hand-over test's second launch, and the kill on close. The results are asserted last, so the
            // downgrade and the removal are checked either way.
            var executable = await AppxExecutableAsync();
            var blackBox = await InstalledNotebook.RunBlackBoxTestsAsync("msix", executable, Token);
            var killOnClose = await InstalledNotebook.KilledRunnerEndsTheAppAsync(executable, Token);
            await InstalledLaunches.CheckAsync("msix", executable, Token, packaged: true);
            AssertNotSelfRegistered("msix");

            var downgrade = await AppxAsync($"Add-AppxPackage '{InstalledNotebook.Package("1.0.0", "msix")}'", expectSuccess: false);
            Assert.Contains("0x80073D06", downgrade, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("2.0.0.0", await AppxVersionAsync());

            await AppxAsync("Get-AppxPackage com.example.Notebook | Remove-AppxPackage", expectSuccess: true);
            Assert.Equal("", await AppxVersionAsync());
            AssertLinkGone("msix");
            InstalledNotebook.AssertDataKept();
            Assert.True(blackBox is null, blackBox);
            Assert.True(killOnClose is null, killOnClose);
        }
        finally
        {
            InstalledNotebook.Kill();
            await InstalledNotebook.PowerShellAsync("Get-AppxPackage com.example.Notebook | Remove-AppxPackage", CancellationToken.None);
        }
    }

    [Fact(Explicit = true)]
    public Task The_MSI_per_user_installs_starts_from_its_shortcut_upgrades_refuses_a_downgrade_and_is_removed() =>
        MsiAsync(perMachine: false);

    [Fact(Explicit = true)]
    public Task The_MSI_per_machine_installs_starts_from_its_shortcut_upgrades_refuses_a_downgrade_and_is_removed() =>
        MsiAsync(perMachine: true);

    private static async Task MsiAsync(bool perMachine)
    {
        string[] scope = perMachine ? ["ALLUSERS=1"] : [];
        var folder = perMachine
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Notebook")
            : Path.Combine(Programs, "Notebook");
        var startMenu = Environment.GetFolderPath(perMachine ? Environment.SpecialFolder.CommonPrograms : Environment.SpecialFolder.Programs);
        var shortcut = Path.Combine(startMenu, "Notebook.lnk");
        var executable = Path.Combine(folder, "Notebook.exe");
        InstalledNotebook.ResetData();
        try
        {
            await MsiexecAsync("/i", "1.0.0", scope, expected: 0);
            Assert.True(File.Exists(shortcut), $"The Start menu entry {shortcut} exists.");
            await InstalledNotebook.StartAndCloseAsync(() => Open(shortcut), "1.0.0", Token);
            InstalledNotebook.SeedPlainPage();

            await MsiexecAsync("/i", "2.0.0", scope, expected: 0);
            Assert.StartsWith("2.0.0", InstalledNotebook.FileVersion(executable), StringComparison.Ordinal);
            await InstalledNotebook.StartAndCloseAsync(() => Open(shortcut), "2.0.0", Token);
            InstalledNotebook.AssertMigrated();
            var blackBox = await InstalledNotebook.RunBlackBoxTestsAsync(perMachine ? "msi-machine" : "msi-user", executable, Token);
            Assert.True(blackBox is null, blackBox);
            await InstalledLaunches.CheckAsync(perMachine ? "msi-machine" : "msi-user", executable, Token);
            AssertNotSelfRegistered(perMachine ? "msi-machine" : "msi-user");

            // MajorUpgrade's downgrade rule: "A newer version of Notebook is already installed.", and 2.0 stays.
            await MsiexecAsync("/i", "1.0.0", scope, expected: 1603);
            Assert.StartsWith("2.0.0", InstalledNotebook.FileVersion(executable), StringComparison.Ordinal);

            await MsiexecAsync("/x", "2.0.0", scope, expected: 0);
            Assert.False(Directory.Exists(folder), $"{folder} is gone.");
            Assert.False(File.Exists(shortcut), $"{shortcut} is gone.");
            AssertLinkGone(perMachine ? "msi-machine" : "msi-user");
            InstalledNotebook.AssertDataKept();
        }
        finally
        {
            InstalledNotebook.Kill();
            if (Directory.Exists(folder))
            {
                await InstalledNotebook.RunAsync("msiexec.exe", ["/x", InstalledNotebook.Package("2.0.0", "msi"), "/qn", .. scope], CancellationToken.None);
            }
        }
    }

    /// <summary>An installed app registers nothing itself: the package did, and the app saw it (decision "M4b step 4").</summary>
    private static void AssertNotSelfRegistered(string label)
    {
        using var entry = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{InstalledNotebook.AppId}");
        Assert.True(entry is null, $"{label}: the app wrote its own installed-apps entry.");
    }

    /// <summary>After the removal no program handles the Notebook's links: the package took its registration away.</summary>
    private static void AssertLinkGone(string label)
    {
        using var scheme = Registry.ClassesRoot.OpenSubKey("spar-notebook");
        Assert.True(scheme is null, $"{label}: spar-notebook: is still registered after the removal.");
        SparSandbox.Note($"{label}: no spar-notebook: handler after the removal");
    }

    private static async Task MsiexecAsync(string action, string version, string[] scope, int expected)
    {
        var log = Path.Combine(TestArtifacts.Results("Notebook.EndToEndTests"), $"msiexec-{action[1..]}-{version}-{(scope.Length > 0 ? "machine" : "user")}.log");
        var (exitCode, _) = await InstalledNotebook.RunAsync(
            "msiexec.exe", [action, InstalledNotebook.Package(version, "msi"), "/qn", "/l*v", log, .. scope], Token);
        Assert.True(exitCode == expected, $"msiexec {action} {version} exited {exitCode}, not {expected}; its log is {log}.");
    }

    private static async Task<string> AppxAsync(string script, bool expectSuccess)
    {
        var (exitCode, output) = await InstalledNotebook.PowerShellAsync($"$ErrorActionPreference = 'Stop'; {script}", Token);
        Assert.True((exitCode == 0) == expectSuccess, $"{script}: exit {exitCode}\n{output}");
        return output;
    }

    private static async Task<string> AppxVersionAsync() =>
        (await InstalledNotebook.PowerShellAsync("(Get-AppxPackage com.example.Notebook).Version", Token)).Output;

    private static async Task<string> AppxExecutableAsync() =>
        Path.Combine((await InstalledNotebook.PowerShellAsync("(Get-AppxPackage com.example.Notebook).InstallLocation", Token)).Output, "Notebook.exe");

    /// <summary>The MSIX's Start menu entry, by its application user model id, as Start opens it.</summary>
    private static async Task OpenFromAppsFolder()
    {
        var family = (await InstalledNotebook.PowerShellAsync("(Get-AppxPackage com.example.Notebook).PackageFamilyName", Token)).Output;
        await Open("explorer.exe", $@"shell:AppsFolder\{family}!App");
    }

    private static Task Open(string file, string? arguments = null)
    {
        var start = new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true };
        if (arguments is not null)
        {
            start.Arguments = arguments;
        }

        System.Diagnostics.Process.Start(start)?.Dispose();
        return Task.CompletedTask;
    }
}
