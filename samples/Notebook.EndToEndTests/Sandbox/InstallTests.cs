using System.Runtime.Versioning;
using Spar;
using Spar.Testing;

namespace Notebook.EndToEndTests;

/// <summary>
/// The exit's proof of M4a (plan, M4a item 10), in a Windows Sandbox of its own (the runner's job <c>notebook/Install</c>,
/// user-session lane): the Notebook's bare executable, its MSIX, and its MSI per user and per machine, each installed at
/// 1.0, started from the entry a user clicks, given a plain page as a Notebook before 2.0 kept one, upgraded to 2.0,
/// started again (the upgrade gives the page its front matter), checked by the black-box tests against the installed
/// executable, refused on a downgrade, and removed with the data root kept.
/// </summary>
[Trait(SparSandbox.Lane, "Install")]
[SupportedOSPlatform("windows")]
public sealed class InstallTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Programs => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");

    [Fact(Explicit = true)]
    public async Task The_bare_executable_is_copied_started_replaced_by_2_0_refuses_1_0_on_its_data_and_is_deleted()
    {
        var folder = Path.Combine(Programs, "Notebook (bare)");
        var executable = Path.Combine(folder, "Notebook.exe");
        InstalledNotebook.ResetData();
        Directory.CreateDirectory(folder);
        try
        {
            File.Copy(InstalledNotebook.Package("1.0.0", "exe"), executable);
            await InstalledNotebook.StartAndCloseAsync(() => Open(executable), "1.0.0", Token);
            InstalledNotebook.SeedPlainPage();

            File.Copy(InstalledNotebook.Package("2.0.0", "exe"), executable, overwrite: true);
            await InstalledNotebook.StartAndCloseAsync(() => Open(executable), "2.0.0", Token);
            InstalledNotebook.AssertMigrated();
            var blackBox = await InstalledNotebook.RunBlackBoxTestsAsync("bare", executable, Token);
            Assert.True(blackBox is null, blackBox);

            await OlderVersionRefusesNewerDataAsync(executable);

            Directory.Delete(folder, recursive: true);
            InstalledNotebook.AssertDataKept();
        }
        finally
        {
            InstalledNotebook.Kill();
        }
    }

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

            // The packaged executable started by its path, as the fixture starts it, while another process of it runs
            // was refused with 0xC0070005 (access denied) in CreateProcess (docs/evidence/m4a-exit.md): so one test at
            // a time, and without the hand-over test, whose second launch needs the first running. The result is
            // asserted last, so the downgrade and the removal are checked either way.
            var blackBox = await InstalledNotebook.RunBlackBoxTestsAsync(
                "msix", await AppxExecutableAsync(), Token, "-parallel", "none", "-method-", "*.A_second_launch_hands_over_*");

            var downgrade = await AppxAsync($"Add-AppxPackage '{InstalledNotebook.Package("1.0.0", "msix")}'", expectSuccess: false);
            Assert.Contains("0x80073D06", downgrade, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("2.0.0.0", await AppxVersionAsync());

            await AppxAsync("Get-AppxPackage com.example.Notebook | Remove-AppxPackage", expectSuccess: true);
            Assert.Equal("", await AppxVersionAsync());
            InstalledNotebook.AssertDataKept();
            Assert.True(blackBox is null, blackBox);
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

            // MajorUpgrade's downgrade rule: "A newer version of Notebook is already installed.", and 2.0 stays.
            await MsiexecAsync("/i", "1.0.0", scope, expected: 1603);
            Assert.StartsWith("2.0.0", InstalledNotebook.FileVersion(executable), StringComparison.Ordinal);

            await MsiexecAsync("/x", "2.0.0", scope, expected: 0);
            Assert.False(Directory.Exists(folder), $"{folder} is gone.");
            Assert.False(File.Exists(shortcut), $"{shortcut} is gone.");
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

    /// <summary>
    /// The 1.0 executable on the data 2.0 left: the black-box fixture starts 2.0 on a data root of its own, then 1.0 on
    /// it, which shows its start-up message and exits with code 12, writing nothing.
    /// </summary>
    private static async Task OlderVersionRefusesNewerDataAsync(string executable)
    {
        var older = Path.Combine(Path.GetDirectoryName(executable)!, "older", "Notebook.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(older)!);
        File.Copy(InstalledNotebook.Package("1.0.0", "exe"), older);
        var newerApp = new SparProject("Installed Notebook", InstalledNotebook.AppId, "Notebook.exe", "");
        var olderApp = new SparProject("Installed Notebook 1.0", InstalledNotebook.AppId, "Notebook.exe", "");
        Environment.SetEnvironmentVariable(newerApp.InstalledVariable, executable);
        Environment.SetEnvironmentVariable(olderApp.InstalledVariable, older);
        try
        {
            string root;
            await using (var newer = await SparBlackBox.LaunchAsync(newerApp, o => o.KeepData = true, Token))
            {
                Assert.Equal(0, await newer.CloseAsync(Token));
                root = newer.DataRoot;
            }

            await using var refused = await SparBlackBox.LaunchAsync(olderApp, o =>
            {
                o.DataRoot = root;
                o.WaitForReady = false;
            }, Token);
            var dialog = await refused.WaitForDialogAsync(TimeSpan.FromSeconds(20), Token);
            Assert.Contains("was last used by version 2.0.0, newer than this version, 1.0.0", dialog.Text, StringComparison.Ordinal);
            await dialog.PressAsync("Close");
            Assert.Equal(12, await refused.WaitForExitAsync(Token));
            SparSandbox.Note($"1.0 on 2.0's data: {dialog}; exit 12");
            Directory.Delete(root, recursive: true);
        }
        finally
        {
            Environment.SetEnvironmentVariable(newerApp.InstalledVariable, null);
            Environment.SetEnvironmentVariable(olderApp.InstalledVariable, null);
        }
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
