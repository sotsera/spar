using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spar;
using WindowHost;

var app = SparApplication.Create(args, spar =>
{
    // --custom-titlebar gives the main window a title bar its page draws, for the title bar's real-input checks, and
    // --capture-protected keeps it out of screen capture, for the capture check (both Sandbox).
    spar.Window(w =>
    {
        w.Size(1000, 700).TitleBar(args.Contains("--custom-titlebar") ? TitleBar.Custom : TitleBar.System);
        if (args.Contains("--capture-protected"))
        {
            w.ProtectFromCapture();
        }

        if (args.Contains("--tray"))
        {
            w.CloseToTray();
        }
    });

    // Window kinds the page opens (decision "M3d's decide-first questions", item 3): notes, any number; one panel, which
    // may call only host.echo of the app's commands; a confirm modal, whose page answers with closeWith.
    spar.Window("note", w => w.Route("/note").Size(600, 400).Zoom(min: 0.5, max: 2));
    spar.Window("panel", w => w.Route("/panel").Size(500, 360).SingleInstance().Commands(c => c.Allow<HostService>("echo")));
    spar.Window("confirm", w => w.Route("/confirm").Size(420, 320).Modal());
    spar.Window("titled", w => w.Route("/titled").Size(640, 420).TitleBar(TitleBar.Custom));
    spar.Window("searchable", w => w.Route("/searchable").Size(640, 420).FindInPage());
    spar.Window("private", w => w.Route("/private").Size(640, 420).ProtectFromCapture());

    // The file types the page opens with their default program; .bat stays refused where the OS reports it can run code.
    spar.Shell(s => s.AllowOpening(".csv", ".bat"));

    // Links and files that open the app (docs/app-model.md 3.24), each written to its log for the black-box tests.
    spar.DeepLinks(d => d.Scheme("windowhost"));
    spar.FileTypes(f => f.Add(".winhost", "Window host file"));
    spar.OnOpen((request, services) => services.GetRequiredService<ILogger<HostService>>().LogInformation(
        "window host open: {What} first={First}",
        request.Link?.ToString() ?? string.Join(" | ", request.Files.Select(Path.GetFileName)),
        request.IsFirstLaunch));

    // Notifications (docs/app-model.md 3.26), whose clicks are written to the log for the Sandbox's black-box tests: a
    // black-box run elsewhere shows none, since a toast would leave its sender in the user's settings.
    spar.Notifications();
    spar.OnNotification((click, services) => services.GetRequiredService<ILogger<HostService>>().LogInformation(
        "window host notification: {Id}/{Button} first={First}", click.Id ?? "-", click.Button ?? "-", click.IsFirstLaunch));

    // The bare executable's own registration (docs/app-model.md 3.25): its black-box tests run with their own per-user
    // folders, where Linux registers in their XDG_DATA_HOME and Windows, whose registry cannot follow them, does not.
    spar.Registration(r => r.OnFirstStart().InstalledAppsEntry());

    // The installation file beside the executable, when a test puts one there (decision "M3b's decide-first questions", item 6).
    spar.InstallationFile();

    // Every close request is recorded, so a test can see which reason reached the backend's guard; the test picks the
    // answer, and how long it takes, through Activity.
    spar.OnCloseRequested(async (request, services, _) =>
    {
        var activity = services.GetRequiredService<Activity>();
        activity.CloseRequested(request);
        if (activity.BackendGuardDelay > TimeSpan.Zero)
        {
            // Ignores its token on purpose: the session end's deadline must hold anyway.
            await Task.Delay(activity.BackendGuardDelay, CancellationToken.None);
        }

        return activity.BackendAnswer;
    });

    // --tray gives the app a tray icon, which its close button hides the main window to (docs/app-model.md 3.5): only on
    // request, since its Production executable also runs on a developer's desktop, where an icon would leave an entry.
    if (args.Contains("--tray"))
    {
        spar.Tray(t => t
            .Icon("assets/tray.png")
            .Tooltip("Window host")
            .OnActivate(TrayAction.ShowWindow)
            .Menu(m => m
                .Item("Open", TrayAction.ShowWindow)
                .Item("hostPing")
                .Item<Activity>("trayNote", "Note from the tray", activity => activity.Noted("tray"))
                .Separator()
                .Item("Quit", TrayAction.Quit)));
    }

    // A C# action (docs/app-model.md 6.4): the page shows it in a menu, and its shortcut runs it while the window has the focus.
    spar.Action<Activity>("hostPing", "Ping the host", activity => activity.Noted("ping"), "Ctrl+Shift+H");

    spar.Services.AddSingleton<Activity>();

    // The upgrade hook (docs/app-model.md 3.23), noted for the tests; --fail-upgrade makes it fail, for exit code 11.
    spar.OnUpgrade((from, to, services) =>
    {
        if (args.Contains("--fail-upgrade"))
        {
            throw new InvalidOperationException("The test asked the upgrade to fail.");
        }

        services.GetRequiredService<Activity>().Noted($"upgrade {from} to {to}");
    });

    // --crash-on-request ends the process when a test writes crash-request in its data folder: "exception" throws on a
    // thread of its own (a crash record), "failfast" calls Environment.FailFast (nothing written; the next start records
    // the unexpected end). Only on request: a crash on the developer's desktop leaves a Windows Error Reporting report.
    if (args.Contains("--crash-on-request"))
    {
        CrashOnRequest.Watch(spar.ResolveFolders().DataRoot);
    }
});
return app.Run();

namespace WindowHost
{
    /// <summary>What the backend saw, for the tests to read through <c>app.Services</c>.</summary>
    public sealed class Activity : IAsyncDisposable
    {
        private readonly Lock _gate = new();
        private readonly List<CloseRequest> _closeRequests = [];
        private readonly List<string> _events = [];
        private int _running;

        /// <summary>What the backend's close guard answers; close unless a test says otherwise.</summary>
        public CloseDecision BackendAnswer { get; set; } = CloseDecision.Close;

        /// <summary>How long the backend's close guard takes, ignoring its token.</summary>
        public TimeSpan BackendGuardDelay { get; set; }

        /// <summary>How long disposing the app's services takes: a slow service's cleanup.</summary>
        public TimeSpan DisposeDelay { get; set; }

        /// <summary>When the services' disposal finished, or null while it has not.</summary>
        public DateTime? DisposedAt { get; private set; }

        /// <summary>Calls that have started and not ended yet.</summary>
        public int Running => Volatile.Read(ref _running);

        public IReadOnlyList<CloseRequest> CloseRequests
        {
            get
            {
                lock (_gate)
                {
                    return [.. _closeRequests];
                }
            }
        }

        /// <summary>"started hold", "cancelled hold", "finished slow" and so on, in order.</summary>
        public IReadOnlyList<string> Events
        {
            get
            {
                lock (_gate)
                {
                    return [.. _events];
                }
            }
        }

        public void CloseRequested(CloseRequest request)
        {
            lock (_gate)
            {
                _closeRequests.Add(request);
            }
        }

        public void Noted(string text) => Add("note " + text);

        public void Started(string name)
        {
            Interlocked.Increment(ref _running);
            Add("started " + name);
        }

        public void Ended(string how, string name)
        {
            Add(how + " " + name);
            Interlocked.Decrement(ref _running);
        }

        public async ValueTask DisposeAsync()
        {
            if (DisposeDelay > TimeSpan.Zero)
            {
                await Task.Delay(DisposeDelay, CancellationToken.None);
            }

            DisposedAt = DateTime.UtcNow;
        }

        private void Add(string text)
        {
            lock (_gate)
            {
                _events.Add(text);
            }
        }
    }

    public sealed record HostRow(int N, string Text);

    /// <summary>The calls the host tests start from the page.</summary>
    [SparContract]
    public sealed class HostService(Activity activity, ISparCall call, IDialogs dialogs, IPower power, ITaskbar taskbar, IResourceUsage usage, IPrinting printing, ILogger<HostService> log)
    {
        private const long Mebibyte = 1024 * 1024;

        /// <summary>
        /// The app's memory for the page's Resources line, the newest only (<c>docs/app-model.md</c> 3.9), each value also
        /// in the log, where the black-box tests read it.
        /// </summary>
        [SparCommand]
        [SparSubscription(LatestOnly = true)]
        public async IAsyncEnumerable<MemoryUsage> Memory([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await foreach (var memory in usage.WatchMemory(TimeSpan.FromSeconds(1), cancellationToken))
            {
                var kinds = string.Join(", ", memory.Engine.Select(process => process.Kind).Distinct().Order());
                log.LogInformation(
                    "Resources: engine {Kinds}; total {Total} MB, engine {Engine} MB, app {App} MB.",
                    kinds, memory.TotalBytes / Mebibyte, memory.EngineBytes / Mebibyte, memory.AppBytes / Mebibyte);
                yield return memory;
            }
        }

        /// <summary>The calling window's page as a Letter landscape PDF into a folder the page granted (<c>IPrinting</c>).</summary>
        [SparCommand]
        public async Task<string> SavePdfIntoAsync(FolderGrant folder, CancellationToken cancellationToken)
        {
            var options = new PdfOptions { Paper = Paper.Letter, Landscape = true };
            var saved = await printing.ToPdfAsync(options, folder, "window-host-letter.pdf", cancellationToken);
            return saved.TryGetValue(out var file) ? "saved " + file.Name : "error " + saved.Error.GetType().Name;
        }

        /// <summary>The data folders' sizes in kilobytes, or why they could not be read; in the log too.</summary>
        [SparCommand]
        public async Task<string> DiskAsync(CancellationToken cancellationToken)
        {
            var disk = await usage.GetDiskAsync(cancellationToken);
            var line = disk.TryGetValue(out var sizes)
                ? $"profile {sizes.ProfileBytes / 1024} kB, data {sizes.AppDataBytes / 1024} kB, cache {sizes.CacheBytes / 1024} kB"
                : "error " + disk.Error.GetType().Name;
            log.LogInformation("Resources: disk {Line}.", line);
            return line;
        }

        /// <summary>Asks from C# (<c>IDialogs</c>) over the calling window: the button chosen, or why there is none.</summary>
        [SparCommand]
        public async Task<string> AskAsync(CancellationToken cancellationToken)
        {
            var options = new MessageOptions("Save the report?", "The report has unsaved changes.", ["Save", "Discard", "Cancel"], "Save")
            {
                Kind = MessageKind.Warning,
                Cancel = "Cancel",
            };
            var answer = await dialogs.MessageAsync(options, cancellationToken);
            if (answer.TryGetValue(out var button))
            {
                return button;
            }

            return answer.Error switch
            {
                DialogError.Dismissed => "dismissed",
                DialogError.Unavailable unavailable => "unavailable: " + unavailable.Reason,
            };
        }

        [SparCommand]
        public Task<string> EchoAsync(string text) => Task.FromResult(text);

        /// <summary>The calling window's taskbar from C# (<c>ITaskbar</c>): paused at 60 %, with <paramref name="count"/> as its badge.</summary>
        [SparCommand]
        public Task PauseTaskbarAsync(int count)
        {
            taskbar.SetProgress(0.6);
            taskbar.SetProgressState(TaskbarProgress.Paused);
            taskbar.SetBadge(count);
            return Task.CompletedTask;
        }

        /// <summary>Keeps the machine awake for a second (<c>IPower.KeepAwake</c>), then lets it sleep again.</summary>
        [SparCommand]
        public async Task KeepAwakeAsync(string reason, CancellationToken cancellationToken)
        {
            using var awake = power.KeepAwake(reason);
            activity.Noted("awake " + reason);
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }

        /// <summary>The id of the window whose page called (<c>ISparCall.Window</c>), or <c>none</c>.</summary>
        [SparCommand]
        public Task<string> CallerWindowAsync() => Task.FromResult(call.Window?.Id ?? "none");

        /// <summary>Records what the page says, such as its close guard's request, so a test reads it after the window closed.</summary>
        [SparCommand]
        public Task NoteAsync(string text)
        {
            activity.Noted(text);
            return Task.CompletedTask;
        }

        /// <summary>Runs until its call is cancelled: a long call that honours cancellation.</summary>
        [SparCommand]
        public async Task<string> HoldAsync(string name, CancellationToken cancellationToken)
        {
            activity.Started(name);
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return name;
            }
            catch (OperationCanceledException)
            {
                activity.Ended("cancelled", name);
                throw;
            }
        }

        /// <summary>The first <paramref name="count"/> rows, as fast as the page takes them: the desktop bridge's stream budget.</summary>
        [SparCommand]
        public async IAsyncEnumerable<HostRow> RowsAsync(int count, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            for (var n = 0; n < count; n++)
            {
                if (n % 1024 == 0)
                {
                    // A real reader awaits between pages of rows; the rest come synchronously.
                    await Task.Yield();
                }

                yield return new HostRow(n, $"row {n}");
            }
        }

        /// <summary>
        /// <paramref name="perSecond"/> ticks offered evenly over one second by a producer that never waits, then it waits:
        /// the desktop bridge's push budget. The buffer holds a whole second, so a page that keeps up loses none.
        /// </summary>
        [SparCommand]
        [SparSubscription(Capacity = 32768)]
        public async IAsyncEnumerable<long> BurstAsync(int perSecond, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            for (long n = 0; n < perSecond; n++)
            {
                var due = TimeSpan.FromSeconds((double)n / perSecond);
                if (due > started.Elapsed + TimeSpan.FromMilliseconds(20))
                {
                    await Task.Delay(due - started.Elapsed, cancellationToken);
                }

                yield return n;
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        /// <summary>
        /// <paramref name="size"/> bytes, each its index modulo 251, as a <c>byte[]</c> handle the page reads on the
        /// origin: the desktop host's blob route and its budget.
        /// </summary>
        [SparCommand]
        public Task<SparBlob> MakeAsync(int size)
        {
            var bytes = new byte[size];
            for (var i = 0; i < size; i++)
            {
                bytes[i] = (byte)(i % 251);
            }

            return Task.FromResult(SparBlob.FromBytes(bytes, "application/octet-stream", "made.bin"));
        }

        /// <summary>A 1×1 PNG for any number, so an <c>&lt;img&gt;</c> shows a resource under the default policy.</summary>
        [SparCommand]
        [SparResource]
        public Task<SparBlob> PixelAsync(int n) => Task.FromResult(SparBlob.FromBytes(
            Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="),
            "image/png"));

        /// <summary>The size of a file the page was given, read in C# from its grant's path.</summary>
        [SparCommand]
        public Task<long> SizeAsync(FileGrant file) => Task.FromResult(new FileInfo(file.Path).Length);

        /// <summary>Takes <paramref name="milliseconds"/> whatever happens: a call that ignores its cancellation.</summary>
        [SparCommand]
        public async Task<string> SlowAsync(int milliseconds)
        {
            activity.Started("slow");
            await Task.Delay(milliseconds, CancellationToken.None);
            activity.Ended("finished", "slow");
            return "slow done";
        }
    }

    /// <summary>
    /// Ends the process when a test asks (<c>--crash-on-request</c>): a thread of its own polls for <c>crash-request</c>
    /// in the data folder and fails the way the file says, so the black box sees what the host records for each.
    /// </summary>
    public static class CrashOnRequest
    {
        public const string FileName = "crash-request";

        public static void Watch(string dataRoot)
        {
            var thread = new Thread(() => Poll(Path.Combine(dataRoot, FileName))) { IsBackground = true, Name = "Crash on request" };
            thread.Start();
        }

        private static void Poll(string path)
        {
            while (!File.Exists(path))
            {
                Thread.Sleep(50);
            }

            var how = File.ReadAllText(path).Trim();
            File.Delete(path);
            if (how == "failfast")
            {
                Environment.FailFast("WindowHost failed fast on request.");
            }

            throw new InvalidOperationException("WindowHost crashed on request.");
        }
    }
}
