using System.Diagnostics;
using System.Runtime.Versioning;
using Spar;
using Spar.Testing;

namespace Notebook.EndToEndTests;

/// <summary>
/// The exit's proof of M4b (plan, M4b item 10) on an installed Notebook, for <see cref="InstallTests"/> and
/// <see cref="BareExecutableTests"/>: a <c>spar-notebook:</c> link and a Markdown file, opened through the shell as a
/// user opens them, reach the app when it is not running (they start it) and when it is (they reach the running
/// instance), and the notification a finished export shows reaches the app when clicked, running and not. Each check
/// waits for the Notebook's own log line, in the guest user's real data root, and notes how long it took.
/// </summary>
[SupportedOSPlatform("windows10.0.17763")]
internal static class InstalledLaunches
{
    private static string Log => Path.Combine(InstalledNotebook.DataRoot, "logs", "app.log");

    /// <summary>
    /// Every check, on an installed Notebook whose data has the page <c>groceries</c>; <paramref name="executable"/> is
    /// the installed executable, which the notification check launches through the black-box fixture, except for a
    /// <paramref name="packaged"/> app, which a link starts with its package identity.
    /// </summary>
    public static async Task CheckAsync(string label, string executable, CancellationToken cancellationToken, bool packaged = false)
    {
        await InstalledNotebook.CloseAsync(cancellationToken);
        var folder = Directory.CreateTempSubdirectory("notebook-open ").FullName;
        var file = Path.Combine(folder, "Trip plans.md");
        await File.WriteAllTextAsync(file, "# Trip\n\n- tickets\n", cancellationToken);
        try
        {
            await OpenAsync(label, "a link, not running", "spar-notebook:page/groceries", "Opened page groceries from a link.", cancellationToken);
            await OpenAsync(label, "a file, running", file, "Opened page trip-plans from a file.", cancellationToken);
            await InstalledNotebook.CloseAsync(cancellationToken);
            await OpenAsync(label, "a file, not running", file, "Opened page trip-plans-2 from a file.", cancellationToken);
            await OpenAsync(label, "a link, running", "spar-notebook:page/trip-plans", "Opened page trip-plans from a link.", cancellationToken);
            await InstalledNotebook.CloseAsync(cancellationToken);

            if (packaged)
            {
                await NotificationThroughPackageAsync(label, cancellationToken);
            }
            else
            {
                await NotificationAsync(label, executable, cancellationToken);
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// Opens <paramref name="target"/> through the shell (<c>ShellExecute</c>, as Explorer and a browser do) and waits
    /// for <paramref name="line"/> in the Notebook's log; afterwards exactly one Notebook runs, whether the open started
    /// it or reached the running one.
    /// </summary>
    private static async Task OpenAsync(string label, string what, string target, string line, CancellationToken cancellationToken)
    {
        var from = LogLength();
        var clock = Stopwatch.StartNew();
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        await UntilLoggedAsync(from, line, TimeSpan.FromSeconds(60), $"{label}: {what}", cancellationToken);
        var logged = clock.ElapsedMilliseconds;

        // A launch that reached the running instance hands over and exits: give it the time to.
        while (Running() != 1 && clock.Elapsed < TimeSpan.FromSeconds(logged / 1000.0 + 10))
        {
            await Task.Delay(100, cancellationToken);
        }

        Assert.True(Running() == 1, $"{label}: {what}: {Running()} Notebook processes run, not one.");
        SparSandbox.Note($"{label}: {what} ({target}) opened its page {logged} ms after the shell's open");
    }

    /// <summary>
    /// The installed Notebook launched by the black-box fixture on the guest user's own folders (so its toasts show):
    /// a page exported through the real save dialog shows a notification, whose click opens the page in the running app;
    /// a second export's notification, clicked on its button after the app ended, starts it and opens the page.
    /// </summary>
    private static async Task NotificationAsync(string label, string executable, CancellationToken cancellationToken)
    {
        var project = new SparProject("Installed Notebook", InstalledNotebook.AppId, "Notebook.exe", "");
        Environment.SetEnvironmentVariable(project.InstalledVariable, executable);
        var guestLocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var evidence = Path.Combine(TestArtifacts.Results("Notebook.EndToEndTests"), "sandbox", label);
        try
        {
            await SandboxNotificationCentre.ClearAsync(cancellationToken);
            await using (var app = await SparBlackBox.LaunchAsync(project, o => o.LocalAppData = guestLocalAppData, cancellationToken))
            {
                await ExportAsync(app, label, cancellationToken);
                await SparSandbox.SaveEvidenceAsync(app, $"{label}-export-notified");

                var from = LogLength();
                var clicked = await SandboxNotificationCentre.ClickNewestAsync(button: false, evidence, cancellationToken);
                await UntilLoggedAsync(from, "Opened page groceries from a notification.", TimeSpan.FromSeconds(30), $"{label}: the toast's body, running", cancellationToken);
                SparSandbox.Note($"{label}: a click on the export's toast opened its page in the running app {clicked.ElapsedMilliseconds} ms after the click");

                await ExportAsync(app, label, cancellationToken);
                // The fixture closes the window it reads, here the page's own; the app ends with its last window.
                await InstalledNotebook.CloseAsync(cancellationToken);
            }

            Assert.Equal(0, Running());
            var later = LogLength();
            var started = await SandboxNotificationCentre.ClickNewestAsync(button: true, evidence, cancellationToken);
            await UntilLoggedAsync(
                later,
                "Opened page groceries from a notification that started the app.",
                TimeSpan.FromSeconds(60),
                $"{label}: the toast's button, not running",
                cancellationToken);
            SparSandbox.Note($"{label}: a click on the toast's button started the app that had ended and opened the page {started.ElapsedMilliseconds} ms after the click");
        }
        finally
        {
            Environment.SetEnvironmentVariable(project.InstalledVariable, null);
            await SandboxNotificationCentre.ClearAsync(CancellationToken.None);
            await InstalledNotebook.CloseAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// The same check for the MSIX, whose toasts need the package's identity. A process has it only when Windows starts
    /// it through the package (Start, a link, a file, a toast), never when the black-box fixture starts the executable
    /// by its path, so here a link starts the app and the exports are made with real keys: Ctrl+E in the page's own
    /// window, then Enter for Save in the save dialog.
    /// </summary>
    private static async Task NotificationThroughPackageAsync(string label, CancellationToken cancellationToken)
    {
        var evidence = Path.Combine(TestArtifacts.Results("Notebook.EndToEndTests"), "sandbox", label);
        try
        {
            await SandboxNotificationCentre.ClearAsync(cancellationToken);
            await OpenAsync(label, "a link, for the export", "spar-notebook:page/groceries", "Opened page groceries from a link.", cancellationToken);
            await ExportWithKeysAsync(label, evidence, "first", cancellationToken);

            var from = LogLength();
            var clicked = await SandboxNotificationCentre.ClickNewestAsync(button: false, evidence, cancellationToken);
            await UntilLoggedAsync(from, "Opened page groceries from a notification.", TimeSpan.FromSeconds(30), $"{label}: the toast's body, running", cancellationToken);
            SparSandbox.Note($"{label}: a click on the export's toast opened its page in the running app {clicked.ElapsedMilliseconds} ms after the click");

            await ExportWithKeysAsync(label, evidence, "second", cancellationToken);
            await InstalledNotebook.CloseAsync(cancellationToken);
            Assert.Equal(0, Running());

            var later = LogLength();
            var started = await SandboxNotificationCentre.ClickNewestAsync(button: true, evidence, cancellationToken);
            await UntilLoggedAsync(
                later,
                "Opened page groceries from a notification that started the app.",
                TimeSpan.FromSeconds(60),
                $"{label}: the toast's button, not running",
                cancellationToken);
            SparSandbox.Note($"{label}: a click on the toast's button started the app that had ended and opened the page {started.ElapsedMilliseconds} ms after the click");
        }
        finally
        {
            await SandboxNotificationCentre.ClearAsync(CancellationToken.None);
            await InstalledNotebook.CloseAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// Ctrl+E in the page's window, which has the focus once a link or a click opened it, and Enter for the save
    /// dialog's Save; an earlier export of the page is deleted first, so the dialog asks nothing more.
    /// </summary>
    private static async Task ExportWithKeysAsync(string label, string evidence, string which, CancellationToken cancellationToken)
    {
        foreach (var earlier in ExportCandidates().Where(File.Exists))
        {
            File.Delete(earlier);
        }

        await Task.Delay(2_000, cancellationToken);
        var from = LogLength();
        RealInput.Press("Control+e");
        await Task.Delay(3_000, cancellationToken);
        Directory.CreateDirectory(evidence);
        ScreenCapture.Save(Path.Combine(evidence, $"export-{which}-dialog.png"));
        RealInput.Press("Enter");

        await UntilLoggedAsync(from, "Notified the export of page groceries.", TimeSpan.FromSeconds(30), $"{label}: the {which} export with keys", cancellationToken);
        var written = ExportCandidates().FirstOrDefault(File.Exists) ?? "a folder the test does not look in";
        SparSandbox.Note($"{label}: the {which} export, made with Ctrl+E and Enter, wrote {written} and was notified");

        // The banner shows about 1.5 s after the toast (the registration spike).
        await Task.Delay(3_000, cancellationToken);
    }

    /// <summary>Where the save dialog puts <c>groceries.md</c> when no folder is chosen: the last one used, else Documents.</summary>
    private static IEnumerable<string> ExportCandidates() =>
        new[]
        {
            Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.Desktop,
            Environment.SpecialFolder.UserProfile,
        }.Select(folder => Path.Combine(Environment.GetFolderPath(folder), "groceries.md"))
        .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "groceries.md"));

    /// <summary>
    /// Exports the page Groceries as a user does: the page in the list, "Export…" in its actions, and Save in the real
    /// save dialog, replacing an earlier export; then waits for the Notebook's log to say the notification was shown.
    /// </summary>
    private static async Task ExportAsync(SparBlackBoxApp app, string label, CancellationToken cancellationToken)
    {
        // The black box reads the app's current window: the main one, where the page is chosen in the list, or after a
        // click on the toast the page's own window, which has no list but the same page actions.
        // The main window's list fills a moment after the window is ready, so it is given 10 s to show the page.
        var listed = app.Window.GetByRole(SparRole.Button, new() { NameRegex = new("^Groceries") }).First;
        var listing = Stopwatch.StartNew();
        while (await listed.CountAsync() == 0 && listing.Elapsed < TimeSpan.FromSeconds(10))
        {
            await Task.Delay(250, cancellationToken);
        }

        if (await listed.CountAsync() > 0)
        {
            await listed.FocusAsync();
            await listed.ClickAsync();
        }

        var actions = app.Window.GetByRole(SparRole.Button, new() { Name = "Page actions", Exact = true });
        await actions.ClickAsync();
        await app.Window.GetByRole(SparRole.Menuitem, new() { Name = "Export…", Exact = true }).ClickAsync();

        var from = LogLength();
        var save = await app.WaitForDialogAsync(TimeSpan.FromSeconds(20), cancellationToken);
        SparSandbox.Note($"{label}: the save dialog '{save.Title}' has the buttons {string.Join(", ", save.Buttons)}");
        await save.PressAsync("Save");

        var clock = Stopwatch.StartNew();
        while (!LoggedSince(from, "Notified the export of page groceries."))
        {
            // The file of an earlier export is there: the dialog asks before replacing it.
            if (await FindDialogAsync(app, cancellationToken) is { } confirm && confirm.Buttons.Contains("Yes"))
            {
                await confirm.PressAsync("Yes");
            }

            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"{label}: the export was not notified within 30 s. Log:\n{Tail()}");
            await Task.Delay(250, cancellationToken);
        }

        // The banner shows about 1.5 s after the toast (the registration spike).
        await Task.Delay(3_000, cancellationToken);
    }

    private static async Task<SparNativeDialog?> FindDialogAsync(SparBlackBoxApp app, CancellationToken cancellationToken)
    {
        try
        {
            return await app.WaitForDialogAsync(TimeSpan.FromMilliseconds(200), cancellationToken);
        }
        catch (TimeoutException)
        {
            return null;
        }
    }

    private static async Task UntilLoggedAsync(long from, string line, TimeSpan limit, string what, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        while (!LoggedSince(from, line))
        {
            if (clock.Elapsed >= limit)
            {
                // "Open with" shows its chooser when another program also handles the type.
                var chooser = Process.GetProcessesByName("OpenWith").Length > 0 ? " The \"Open with\" chooser is open." : "";
                Assert.Fail($"{what}: the Notebook's log never said \"{line}\" within {limit.TotalSeconds:0} s.{chooser} Its end:\n{Tail()}");
            }

            await Task.Delay(100, cancellationToken);
        }
    }

    private static int Running()
    {
        var processes = Process.GetProcessesByName("Notebook");
        foreach (var process in processes)
        {
            process.Dispose();
        }

        return processes.Length;
    }

    /// <summary>The log's length in characters, as <see cref="LoggedSince"/> counts them.</summary>
    private static long LogLength() => ReadShared().Length;

    private static bool LoggedSince(long from, string line)
    {
        var text = ReadShared();
        return text.Length > from && text[(int)Math.Min(from, text.Length)..].Contains(line, StringComparison.Ordinal);
    }

    private static string Tail() => string.Join('\n', ReadShared().Split('\n').TakeLast(20));

    private static string ReadShared()
    {
        if (!File.Exists(Log))
        {
            return "";
        }

        using var stream = new FileStream(Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
