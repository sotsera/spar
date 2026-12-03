using System.Diagnostics;
using System.Runtime.Versioning;
using Spar.Files;
using Spar.Hosting;
using Spar.Linux;

namespace Spar.WindowTests;

/// <summary>
/// The Linux host's file dialog and credential store against the session bus of the window tests' private session
/// (decisions "M3c's decide-first questions", items 4, 6 and 7, and "The drop design, from the file-drop spike", item
/// 4): with no file-chooser portal the dialog is unavailable and GTK's own chooser never opens; where no Secret Service can
/// start a credential is unavailable, never a file; with GNOME Keyring's daemon on the bus, a secret is stored, read,
/// replaced and deleted. A window opens first, so the private session (Xvfb, its D-Bus, the private home) exists.
/// </summary>
[SupportedOSPlatform("linux")]
[Trait("Surface", "Window")]
public sealed class LinuxNativeServicesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_a_portal_the_file_dialog_is_unavailable_and_shows_nothing()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The Linux host's file dialog.");
        await using var host = await HostPage.OpenAsync();
        var dialogs = new FileDialogHost(null!, () => 0, new HostLog(standardError: false));

        var shown = await dialogs.ShowAsync(new FileDialogRequest(FileDialogKind.Open, "Pick", [], null), Token);

        var unavailable = Assert.IsType<FileDialogError.Unavailable>(shown.Error);
        Assert.Contains("file-chooser portal", unavailable.Reason, StringComparison.Ordinal);
        Assert.Contains("xdg-desktop-portal", unavailable.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_Secret_Service_keeps_a_secret_and_without_one_a_credential_is_unavailable()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The Linux host's credential store.");
        await using var host = await HostPage.OpenAsync();
        var store = new LinuxCredentials("com.example.SparTests");

        // Where no Secret Service can start, unavailable with the bus's reason. Where GNOME Keyring is installed, the bus
        // starts its daemon on the first call (D-Bus activation), so the call finds a service.
        var daemon = WhereIs("gnome-keyring-daemon");
        if (daemon is null)
        {
            var before = await store.GetAsync("prod-sql", Token);
            var refused = Assert.IsType<CredentialError.Unavailable>(before.Error);
            Assert.Contains("Secret Service", refused.Reason, StringComparison.Ordinal);
            Assert.SkipWhen(Environment.GetEnvironmentVariable("CI") != "true", "gnome-keyring-daemon is not installed here; Spar's Linux CI image has it.");
            Assert.Fail("gnome-keyring-daemon is not on PATH in the CI image.");
        }

        using var keyring = StartKeyring(daemon);
        try
        {
            await WaitForOwnerAsync(keyring);
            await WaitForServiceAsync(store, keyring);
            var missing = await store.GetAsync("prod-sql", Token);
            var stored = await store.SetAsync("prod-sql", "p@ss wörd", Token);
            var read = await store.GetAsync("prod-sql", Token);
            var replaced = await store.SetAsync("prod-sql", "second", Token);
            var again = await store.GetAsync("prod-sql", Token);
            var tooLarge = await store.SetAsync("big", new string('x', ICredentialStore.MaxSecretBytes + 1), Token);
            var deleted = await store.DeleteAsync("prod-sql", Token);
            var deletedAgain = await store.DeleteAsync("prod-sql", Token);
            var gone = await store.ExistsAsync("prod-sql", Token);

            Assert.True(missing.IsError && missing.Error is CredentialError.NotFound, $"Expected NotFound, got {(missing.IsError ? missing.Error : "a secret")}.");
            Assert.True(stored.IsSuccess, stored.IsError ? stored.Error.ToString() : "");
            Assert.Equal("p@ss wörd", read.Value);
            Assert.True(replaced.IsSuccess);
            Assert.Equal("second", again.Value);
            Assert.Equal(new CredentialError.TooLarge(ICredentialStore.MaxSecretBytes), tooLarge.Error);
            Assert.True(deleted.IsSuccess);
            Assert.True(deletedAgain.IsSuccess);
            Assert.False(gone.Value);
        }
        finally
        {
            keyring.Kill(entireProcessTree: true);
            await keyring.WaitForExitAsync(CancellationToken.None);
        }
    }

    /// <summary>The keyring's daemon on the private session's bus, its keyring unlocked with an empty password.</summary>
    private static Process StartKeyring(string daemon)
    {
        // With --replace: an earlier test of the run may have made the bus start one of its own (D-Bus activation), whose
        // keyring is locked and has no login collection; it passed alone and failed in CI's full run (M3's CI runs).
        var start = new ProcessStartInfo(daemon, ["--replace", "--foreground", "--unlock", "--components=secrets"])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var name in new[] { "DBUS_SESSION_BUS_ADDRESS", "HOME", "XDG_RUNTIME_DIR", "XDG_DATA_HOME", "XDG_CONFIG_HOME", "XDG_CACHE_HOME" })
        {
            if (Environment.GetEnvironmentVariable(name) is { } value)
            {
                start.Environment[name] = value;
            }
        }

        var process = Process.Start(start) ?? throw new InvalidOperationException("gnome-keyring-daemon did not start.");
        process.StandardInput.Write("\n");
        process.StandardInput.Close();
        return process;
    }

    /// <summary>
    /// Waits until the daemon can store a secret. A lookup is not enough: the daemon answers searches on the bus before
    /// it has made its login keyring from the password on standard input, and a store then failed with "Object does not
    /// exist at path /org/freedesktop/secrets/collection/login" (M3's first CI run).
    /// </summary>
    private static async Task WaitForServiceAsync(LinuxCredentials store, Process keyring)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            var probe = await store.SetAsync("probe", "probe", Token);
            if (probe.IsSuccess)
            {
                Assert.True((await store.DeleteAsync("probe", Token)).IsSuccess);
                return;
            }

            if (DateTime.UtcNow >= until)
            {
                // Built only now: Describe ends the daemon to read what it said.
                Assert.Fail($"The Secret Service did not answer within 10 s: {probe.Error}. The keyring daemon: {Describe(keyring)}");
            }

            await Task.Delay(100, Token);
        }
    }

    /// <summary>
    /// Waits until <c>org.freedesktop.secrets</c> belongs to the daemon the test started, by its process id
    /// (<c>GetConnectionUnixProcessID</c>, which starts nothing). In the full run the bus had already started a daemon of
    /// its own for the name (D-Bus activation, traced with strace in the CI image: <c>--start</c>, before this test), locked
    /// and without the login collection; any owner was not enough, and the test's store calls went to that one (M3's CI
    /// runs).
    /// </summary>
    private static async Task WaitForOwnerAsync(Process keyring)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        var owner = "";
        while (true)
        {
            var asked = await Process.RunAndCaptureTextAsync(new ProcessStartInfo("dbus-send",
                ["--session", "--print-reply", "--dest=org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus.GetConnectionUnixProcessID", "string:org.freedesktop.secrets"])
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            }, Token);
            owner = (asked.StandardOutput + asked.StandardError).Trim();
            if (owner.EndsWith($"uint32 {keyring.Id}", StringComparison.Ordinal))
            {
                return;
            }

            if (DateTime.UtcNow >= until)
            {
                Assert.Fail($"org.freedesktop.secrets was not the test's daemon (pid {keyring.Id}) within 10 s: {owner}; the daemon: {Describe(keyring)}");
            }

            await Task.Delay(20, Token);
        }
    }

    /// <summary>Whether the keyring daemon the test started is still running, and what it said if it ended.</summary>
    private static string Describe(Process keyring)
    {
        var running = !keyring.HasExited;
        if (running)
        {
            keyring.Kill();
            keyring.WaitForExit(5000);
        }

        var data = Environment.GetEnvironmentVariable("XDG_DATA_HOME") ?? "";
        var keyrings = Path.Combine(data, "keyrings");
        var files = Directory.Exists(keyrings) ? string.Join(", ", Directory.GetFiles(keyrings).Select(Path.GetFileName)) : "no folder";
        var said = $"{keyring.StandardError.ReadToEnd().Trim()} {keyring.StandardOutput.ReadToEnd().Trim()}";
        return $"{(running ? "was running, ended by the test" : $"had ended with {keyring.ExitCode}")}; {keyrings}: {files}; it said: {said}";
    }

    /// <summary>
    /// The desktop's shell in the window tests' private session, where no program is registered and no file manager
    /// answers on the bus: a file has no program (GIO finds no default handler) and showing a folder falls back to its
    /// default handler, which fails with the desktop's reason. Nothing is launched.
    /// </summary>
    [Fact]
    public async Task Without_programs_a_file_has_no_handler_and_showing_a_folder_fails_with_the_reason()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The Linux host's shell.");
        await using var host = await HostPage.OpenAsync();
        var folder = Directory.CreateDirectory(Path.Combine(host.App.Folders.DataRoot, "shell")).FullName;
        var csv = Path.Combine(folder, "report.csv");
        await File.WriteAllTextAsync(csv, "a,b", Token);
        var shell = new LinuxShell();

        var opened = await shell.OpenFileAsync(csv, Token);
        var shown = await shell.RevealAsync(folder, isFolder: true, Token);

        Assert.IsType<ShellError.NoHandler>(opened.Error);
        Assert.Contains("the desktop could not open the folder", Assert.IsType<ShellError.Failed>(shown.Error).Reason, StringComparison.Ordinal);
    }

    private static string? WhereIs(string name) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':')
            .Select(folder => Path.Combine(folder, name))
            .FirstOrDefault(File.Exists);
}
