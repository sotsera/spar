using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32;
using Spar;
using Spar.Testing;

namespace Notebook.EndToEndTests;

/// <summary>
/// The Notebook's bare executable as a standard user (plan, M4a item 10 and M4b item 10), in a Windows Sandbox of its
/// own whose user the runner took out of Administrators (the job <c>notebook/StandardUser</c>): copied into the user's
/// programs folder, started (it registers its link, its file type and its notifications for the user on its first
/// start, with an entry in the installed apps), replaced by 2.0, checked by the black-box tests and by the links, files
/// and notifications that reach it, refused by 1.0 on 2.0's data, and removed through its installed-apps entry, which
/// takes every registration away, before its folder is deleted.
/// </summary>
[Trait(SparSandbox.Lane, "StandardUser")]
[SupportedOSPlatform("windows10.0.17763")]
public sealed class BareExecutableTests
{
    private const string Entry = $@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{InstalledNotebook.AppId}";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Programs => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");

    [Fact(Explicit = true)]
    public async Task The_bare_executable_registers_itself_for_a_standard_user_opens_links_files_and_notifications_and_removes_itself()
    {
        using (var identity = WindowsIdentity.GetCurrent())
        {
            Assert.False(new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator), "The guest's user is a standard user.");
            SparSandbox.Note($"bare: running as {identity.Name}, not an administrator");
        }

        var folder = Path.Combine(Programs, "Notebook (bare)");
        var executable = Path.Combine(folder, "Notebook.exe");
        InstalledNotebook.ResetData();
        Directory.CreateDirectory(folder);
        try
        {
            File.Copy(InstalledNotebook.Package("1.0.0", "exe"), executable);
            await InstalledNotebook.StartAndCloseAsync(() => Open(executable), "1.0.0", Token);
            Assert.Equal($"\"{executable}\" --spar-unregister", UninstallString());
            Assert.NotNull(Registry.CurrentUser.OpenSubKey(@"Software\Classes\spar-notebook"));
            InstalledNotebook.SeedPlainPage();

            File.Copy(InstalledNotebook.Package("2.0.0", "exe"), executable, overwrite: true);
            await InstalledNotebook.StartAndCloseAsync(() => Open(executable), "2.0.0", Token);
            InstalledNotebook.AssertMigrated();
            var blackBox = await InstalledNotebook.RunBlackBoxTestsAsync("bare", executable, Token);
            Assert.True(blackBox is null, blackBox);
            await InstalledLaunches.CheckAsync("bare", executable, Token);

            await OlderVersionRefusesNewerDataAsync(executable);

            // The installed-apps entry's own command line, as Settings starts it: the quoted executable and its arguments.
            var (file, arguments) = Split(UninstallString()!);
            var (exitCode, output) = await InstalledNotebook.RunAsync(file, arguments, Token);
            Assert.True(exitCode == 0, $"The entry's command exited {exitCode}: {output}");
            Assert.Null(UninstallString());
            Assert.Null(Registry.CurrentUser.OpenSubKey(@"Software\Classes\spar-notebook"));
            Assert.Null(Registry.CurrentUser.OpenSubKey($@"Software\Classes\AppUserModelId\{InstalledNotebook.AppId}"));
            SparSandbox.Note("bare: its installed-apps entry's command removed the entry, the link, the file type and the notification keys");

            Directory.Delete(folder, recursive: true);
            InstalledNotebook.AssertDataKept();
        }
        finally
        {
            InstalledNotebook.Kill();
        }
    }

    private static string? UninstallString()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Entry);
        return key?.GetValue("UninstallString") as string;
    }

    /// <summary>A command line of a quoted executable and plain arguments, the shape the entry writes.</summary>
    private static (string File, string[] Arguments) Split(string commandLine)
    {
        Assert.StartsWith("\"", commandLine);
        var end = commandLine.IndexOf('"', 1);
        Assert.True(end > 1, $"No closing quote in {commandLine}");

        var file = commandLine[1..end];
        var arguments = commandLine[(end + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return (file, arguments);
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

    private static Task Open(string file)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true })?.Dispose();
        return Task.CompletedTask;
    }
}
