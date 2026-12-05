using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using Spar.Testing;

namespace Notebook.EndToEndTests;

/// <summary>
/// The Notebook as a user installs it in the guest, for <see cref="InstallTests"/>: its packages (the payload's
/// <c>notebook-packages/1.0.0</c> and <c>2.0.0</c>, which Spar.SandboxTests publishes and signs with a test certificate
/// trusted only in the guest), its real data root under the guest user's <c>%LOCALAPPDATA%</c>, its starts from the
/// entry a user clicks, and the black-box tests run against the installed executable.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class InstalledNotebook
{
    public const string AppId = "com.example.Notebook";

    private static readonly Lock Trust = new();
    private static bool _trusted;

    public static string Packages => Path.Combine(AppContext.BaseDirectory, "notebook-packages");

    public static string DataRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppId);

    public static string Pages => Path.Combine(DataRoot, "data", "pages");

    private static string Log => Path.Combine(DataRoot, "logs", "app.log");

    /// <summary>A package of one version: <c>Notebook-&lt;version&gt;-x64.&lt;format&gt;</c>.</summary>
    public static string Package(string version, string format) =>
        Path.Combine(Packages, version, $"Notebook-{version}-x64.{format}");

    /// <summary>The test certificate in the guest machine's TrustedPeople store, which an MSIX's signature needs.</summary>
    public static void TrustCertificate()
    {
        lock (Trust)
        {
            if (_trusted)
            {
                return;
            }

            using var certificate = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(Packages, "notebook.cer"));
            using var store = new X509Store(StoreName.TrustedPeople, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadWrite);
            store.Add(certificate);
            _trusted = true;
        }
    }

    /// <summary>No data from an earlier scenario: each one starts as a first install does.</summary>
    public static void ResetData()
    {
        if (Directory.Exists(DataRoot))
        {
            Directory.Delete(DataRoot, recursive: true);
        }
    }

    /// <summary>
    /// Starts the app the way <paramref name="launch"/> does (its Start menu entry, or the file), waits for the host's
    /// <c>ui-ready</c> line in its log and for its data root to record <paramref name="version"/>, and closes its window.
    /// </summary>
    public static async Task StartAndCloseAsync(Func<Task> launch, string version, CancellationToken cancellationToken)
    {
        var from = File.Exists(Log) ? new FileInfo(Log).Length : 0;
        var clock = Stopwatch.StartNew();
        await launch();

        while (!ReadySince(from) || !Recorded(version))
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), $"Notebook {version} was not ready after 60 s. Log:\n{Tail()}");
            await Task.Delay(250, cancellationToken);
        }

        SparSandbox.Note($"Notebook {version} ready {clock.ElapsedMilliseconds} ms after its start");
        await CloseAsync(cancellationToken);
    }

    /// <summary>
    /// Closes every running Notebook through its window, as the user's close does, and waits for it to exit, then for
    /// its browser: the app does not wait for WebView2's browser process, which still wrote into the data root's profile
    /// (<c>BookmarkMergedSurfaceOrdering</c>) a second after the app exited, while the next black-box test took its
    /// snapshot of that folder. The browser holds <c>EBWebView\lockfile</c> while it lives.
    /// </summary>
    public static async Task CloseAsync(CancellationToken cancellationToken)
    {
        foreach (var process in Process.GetProcessesByName("Notebook"))
        {
            using (process)
            {
                await CloseWindowsAsync(process, cancellationToken);
            }
        }

        var browserLock = Path.Combine(DataRoot, "WebView2", "EBWebView", "lockfile");
        var clock = Stopwatch.StartNew();
        while (File.Exists(browserLock))
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"The Notebook's browser still holds {browserLock} 20 s after the app exited.");
            await Task.Delay(100, cancellationToken);
        }
    }

    /// <summary>
    /// Closes the process's windows one by one, as a user would: a link or a file may have opened pages in windows of
    /// their own, and the app ends only when its last window closes. <see cref="Process.MainWindowHandle"/> names one
    /// window at a time, so each pass refreshes it and closes the next.
    /// </summary>
    private static async Task CloseWindowsAsync(Process process, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        while (!process.HasExited)
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(20))
            {
                throw new TimeoutException($"Notebook {process.Id} still runs 20 s after its windows were closed.");
            }

            process.Refresh();
            process.CloseMainWindow();

            using var pass = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            pass.CancelAfter(TimeSpan.FromMilliseconds(500));
            try
            {
                await process.WaitForExitAsync(pass.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Still running: the next pass closes the window that is now its main one.
            }
        }
    }

    /// <summary>Stops whatever a failed scenario left running, so the next one starts clean.</summary>
    public static void Kill()
    {
        foreach (var process in Process.GetProcessesByName("Notebook"))
        {
            using (process)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(10_000);
            }
        }
    }

    /// <summary>A plain Markdown file in the pages folder, as a Notebook before 2.0 kept a page.</summary>
    public static void SeedPlainPage()
    {
        Directory.CreateDirectory(Pages);
        File.WriteAllText(Path.Combine(Pages, "Groceries.md"), "- Bread\n- Olives\n");
    }

    /// <summary>2.0's upgrade gave the plain file a front matter, under the page's id, and logged it.</summary>
    public static void AssertMigrated()
    {
        Assert.Equal(["groceries.md"], Directory.GetFiles(Pages).Select(Path.GetFileName));
        var page = File.ReadAllText(Path.Combine(Pages, "groceries.md"));
        Assert.StartsWith("---\ntitle: Groceries\nrevision: 1\nupdated: ", page, StringComparison.Ordinal);
        Assert.EndsWith("---\n- Bread\n- Olives\n", page, StringComparison.Ordinal);
        Assert.Contains("Gave 1 pages from before 2.0 a front matter (groceries)", ReadShared(Log), StringComparison.Ordinal);
    }

    /// <summary>The data root a removal leaves: 2.0's record and the migrated page.</summary>
    public static void AssertDataKept()
    {
        Assert.True(Recorded("2.0.0"), "The data root still records 2.0.0.");
        Assert.True(File.Exists(Path.Combine(Pages, "groceries.md")), "The page stays after the removal.");
    }

    /// <summary>
    /// The black-box tests (trait Surface=BlackBox) run by this payload's own executable against
    /// <paramref name="executable"/>, which <c>SPAR_BLACKBOX_EXECUTABLE_NOTEBOOK</c> names, with the runner's
    /// <paramref name="runnerArguments"/> added; their whole output goes to <c>blackbox-<paramref name="label"/>.txt</c>
    /// in the results. Null when they pass, otherwise the failure's message.
    /// </summary>
    public static async Task<string?> RunBlackBoxTestsAsync(
        string label, string executable, CancellationToken cancellationToken, params string[] runnerArguments)
    {
        List<string> arguments = ["-trait", "Surface=BlackBox", .. runnerArguments];
        var start = new ProcessStartInfo(Environment.ProcessPath!, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        start.Environment[Projects.Notebook.InstalledVariable] = executable;

        var clock = Stopwatch.StartNew();
        var result = await Process.RunAndCaptureTextAsync(start, cancellationToken);
        var summary = result.StandardOutput.Split('\n').Select(line => line.TrimEnd()).Where(line => line.Length > 0).TakeLast(8);
        var failed = result.StandardOutput.Split('\n').Select(line => line.Trim()).Where(line => line.EndsWith("[FAIL]", StringComparison.Ordinal));
        var output = Path.Combine(TestArtifacts.Results("Notebook.EndToEndTests"), $"blackbox-{label}.txt");
        await File.WriteAllTextAsync(output, result.StandardOutput + "\n" + result.StandardError, cancellationToken);
        SparSandbox.Note($"black-box tests against {executable} ({string.Join(' ', arguments)}): exit {result.ExitStatus.ExitCode} in {clock.Elapsed.TotalSeconds:0.0} s; failed: [{string.Join(", ", failed)}]; {string.Join(" / ", summary)}");
        return result.ExitStatus.ExitCode == 0
            ? null
            : $"The black-box tests failed against {executable}: {string.Join(", ", failed)}; their output is {output}.";
    }

    /// <summary>
    /// The fixture's kill on close, for an installed <paramref name="executable"/>: a test process of its own launches
    /// the app (<see cref="InstalledAppHolder"/>) and is killed without disposing it; every process of the app's job, the
    /// browser's included, must end within 10 s. Null when they did, otherwise the failure's message.
    /// </summary>
    public static async Task<string?> KilledRunnerEndsTheAppAsync(string executable, CancellationToken cancellationToken)
    {
        var file = Path.Combine(Path.GetTempPath(), $"notebook-holder-{Guid.NewGuid():N}.txt");
        string[] arguments = ["-explicit", "only", "-method", $"*.{nameof(InstalledAppHolder.Holds_the_app_until_its_test_process_is_killed)}"];
        var start = new ProcessStartInfo(Environment.ProcessPath!, arguments)
        {
            WorkingDirectory = AppContext.BaseDirectory,
            StandardOutputHandle = File.OpenNullHandle(),
            StandardErrorHandle = File.OpenNullHandle(),
        };
        start.Environment[Projects.Notebook.InstalledVariable] = executable;
        start.Environment[InstalledAppHolder.FileVariable] = file;

        using var runner = Process.Start(start)!;
        var clock = Stopwatch.StartNew();
        while (!File.Exists(file))
        {
            if (runner.HasExited || clock.Elapsed > TimeSpan.FromSeconds(60))
            {
                runner.Kill();
                return $"The holder never wrote its process ids (runner exited: {runner.HasExited}).";
            }

            await Task.Delay(100, cancellationToken);
        }

        var ids = File.ReadAllText(file).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
        File.Delete(file);
        runner.Kill(entireProcessTree: false);
        clock.Restart();
        while (ids.Any(Running) && clock.Elapsed < TimeSpan.FromSeconds(10))
        {
            await Task.Delay(25, cancellationToken);
        }

        var left = ids.Where(Running).ToArray();
        SparSandbox.Note($"kill on close: {ids.Length} processes in the job ({string.Join(' ', ids)}); {left.Length} left {clock.ElapsedMilliseconds} ms after the runner was killed");
        if (ids.Length < 2)
        {
            return $"The job held {ids.Length} process, not the app and its browser.";
        }

        return left.Length == 0 ? null : $"Killing the test process left {string.Join(", ", left)} of {string.Join(", ", ids)} running.";
    }

    /// <summary>Runs a tool to its end; its exit code and output.</summary>
    public static async Task<(int ExitCode, string Output)> RunAsync(string file, IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var result = await Process.RunAndCaptureTextAsync(new ProcessStartInfo(file, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        }, cancellationToken);
        var output = (result.StandardOutput + result.StandardError).Trim();
        SparSandbox.Note($"{Path.GetFileName(file)} {string.Join(' ', arguments)}: exit {result.ExitStatus.ExitCode} in {clock.Elapsed.TotalSeconds:0.0} s");
        return (result.ExitStatus.ExitCode, output);
    }

    /// <summary>Windows PowerShell, for the Appx module.</summary>
    public static Task<(int ExitCode, string Output)> PowerShellAsync(string script, CancellationToken cancellationToken) =>
        RunAsync("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", script], cancellationToken);

    /// <summary>The installed executable's file version, as the installer left it.</summary>
    public static string? FileVersion(string executable) =>
        File.Exists(executable) ? FileVersionInfo.GetVersionInfo(executable).FileVersion : null;

    private static bool Recorded(string version)
    {
        var record = Path.Combine(DataRoot, "app-version.json");
        return File.Exists(record) && ReadShared(record).Contains($"\"{version}\"", StringComparison.Ordinal);
    }

    private static bool ReadySince(long from)
    {
        if (!File.Exists(Log))
        {
            return false;
        }

        var text = ReadShared(Log);
        return text.Length > from && text[(int)Math.Min(from, text.Length)..].Contains(" ui-ready at ", StringComparison.Ordinal);
    }

    private static bool Running(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string Tail() => File.Exists(Log) ? string.Join('\n', ReadShared(Log).Split('\n').TakeLast(20)) : "(no log)";

    /// <summary>Reads a file the app may be writing.</summary>
    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
