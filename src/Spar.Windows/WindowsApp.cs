using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Spar.AppWindows;
using Spar.Health;
using Spar.Hosting;
using Spar.HotReload;
using Spar.Logging;
using Spar.Runtime;
using Spar.Upgrades;
using Windows.Win32;
using FILETIME = System.Runtime.InteropServices.ComTypes.FILETIME;

namespace Spar.Windows;

/// <summary>
/// One run of the app on Windows. Before anything else, the start-up of plan section 3: the Windows check, single
/// instance (a later launch hands its arguments to the running one and exits), and the WebView2 Runtime check, each
/// failure reported with its fixed exit code. Then the app's services, built on the thread pool while the main window
/// (<see cref="AppWindow"/>) shows and starts its WebView on the UI thread. From the teardown on,
/// <see cref="ShutdownWatch"/> watches for a shutdown that does not finish.
/// </summary>
internal sealed partial class WindowsApp : IAppWindowOwner, IAppWindowHost
{
    /// <summary>The longest AppUserModelID Windows takes.</summary>
    private const int MaxAppUserModelId = 128;

    /// <summary>How long the process waits at exit for a relaunch handler that is still running.</summary>
    private const int RelaunchSettleMilliseconds = 3_000;

    /// <summary>How long the process waits at exit for the page hang hook to see its last change.</summary>
    private const int HookSettleMilliseconds = 3_000;

    private readonly SparApp _app;
    private readonly HostLog _log = new();
    private readonly WindowsShell _shell = new();
    private WindowsTray? _tray;
    private readonly bool _automated = SparDevelopment.IsAutomatedFromEnvironment();
    private readonly string _title;
    private readonly SparFolders _folders;
    private readonly BrowserProfile _profile;
    private readonly string _identity;
    private readonly RelaunchQueue _relaunches;
    private readonly PageHangHook _hangHook;
    private LogLevels? _levels;
    private SingleInstance? _instance;
    private readonly AppHealth _health;
    private bool _endedCleanly;
    private SparRunningApp? _running;
    private UiThread? _ui;
    private AppWindow? _window;
    private AppWindowSet? _windowSet;
    private Task<SparRunningApp>? _built;
    private ShutdownWatch? _shutdown;
    private DevServer.DevServerSession? _devServer;
    private Spar.Devtools.DevtoolsHost? _devtools;
    private SystemServices.SystemEventWindow? _systemEvents;
    private SystemServices.WindowsNetwork? _network;
    private int _stopped;

    /// <summary>What a start-up report needs from this run.</summary>
    private StartupContext Startup => new(_title, _app.Builder.StartupProblemHandler, _log, _automated);

    public WindowsApp(SparApp app)
    {
        _app = app;
        _title = app.Catalog.AppAssembly?.GetName().Name ?? "Spar";
        _identity = SparFolders.ChannelId(app.AppId, SparDevelopment.IsSupported);
        _folders = app.Builder.ResolveFolders();
        _health = new AppHealth(_folders, app.AppId, app.Catalog.AppAssembly);
        _profile = new BrowserProfile(_folders.Profile) { InMemory = _folders.BrowserDataInMemory };
        _relaunches = app.Builder.CreateLaunchQueue(_log.Logger);
        _hangHook = new PageHangHook(app.Builder.PageHangHandler, _log.Logger);
    }

    public int Run()
    {
        // The levels first, so the host's first line is filtered as the app asked; logging.json is a small local file.
        // Without a file (spar.Logging(l => l.WithoutFile())), the host's early lines go to standard error only.
        // An installation file that cannot be used stops the start before anything else, with its key named.
        if (_app.Builder.InstallationProblem is { } installation)
        {
            var refused = StartupFailure.ReportConfiguration(installation, AppWindow.StartFailedExitCode, Startup);
            _log.Close();
            return refused;
        }

        // A data root on a network drive is refused before the log file or logging.json is touched there.
        if (SparFolders.DataRootProblem(_folders.DataRoot) is { } networkRoot)
        {
            var refused = StartupFailure.ReportConfiguration(networkRoot, AppWindow.StartFailedExitCode, Startup);
            _log.Close();
            return refused;
        }

        var logging = _app.Builder.LoggingOptions;
        _levels = SparLogging.Levels(logging, _folders.DataRoot, SparDevelopment.IsSupported, out var problem);
        if (logging.WritesFile)
        {
            _log.UseFile(_folders.Logs, _levels, logging.FileRotation);
        }

        // From here an unhandled exception leaves a crash record (the process's own handler, never a test process's).
        CrashHandler.Install(_health, _log);

        _log.Info($"Host started {ProcessAgeMilliseconds():0.0} ms after the process; {BuildIdentity.Describe(_app.Catalog.BuildIdentity.Span)}.");
        if (_app.Builder.Installation is { } installed)
        {
            _log.Info($"Installation file {installed.Path} sets {installed.Describe()}.");
        }

        if (problem is not null)
        {
            _log.Warn(problem);
        }

        try
        {
            // --spar-unregister removes the app's own registration and ends the run: no window, no other check.
            if (Spar.Registration.Unregistration.IsRequested(_app.Builder.Args))
            {
                _endedCleanly = true;
                return Unregister();
            }

            if (Configure() is { } configurationFailed)
            {
                return configurationFailed;
            }

            var exitCode = CheckThenRun();
            _endedCleanly = true;
            return exitCode;
        }
        finally
        {
            // The mark ends before the lock is released, so the next instance never takes a clean exit for a crash.
            if (_endedCleanly && _instance is not null)
            {
                _health.End();
            }

            // The folders the app removes at exit go while this instance still holds the lock, the logs after the log closes.
            var removing = _instance is not null && _folders.RemovedOnExit.Count > 0;
            if (removing)
            {
                WaitForBrowserToLetGo();
                FolderRemoval.Remove(_folders, includeLogs: false, _log.Warn);
            }

            _log.Close();
            if (removing && FolderRemoval.RemovesLogs(_folders))
            {
                FolderRemoval.Remove(_folders with { RemovedOnExit = [SparFolder.Logs] }, includeLogs: true, _ => { });
            }

            // The pipe closes before the lock is released, so no launch is acknowledged by a closing app.
            _instance?.Dispose();
            _shutdown?.Complete();
        }
    }

    /// <summary>
    /// Waits, at most 3 s, for the browser's processes to let go of the profile before it is removed: they hold its lock
    /// file until they exit, about 160 ms after the environment is released (decision "Profiles and shutdown").
    /// </summary>
    private void WaitForBrowserToLetGo()
    {
        var lockFile = Path.Combine(_folders.Profile, "EBWebView", "lockfile");
        var deadline = Environment.TickCount64 + 3_000;
        while (Environment.TickCount64 < deadline)
        {
            try
            {
                if (!File.Exists(lockFile))
                {
                    return;
                }

                // Opening it alone succeeds only once no browser process holds it.
                using (new FileStream(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    return;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(20);
            }
        }

        _log.Warn("The browser's processes still held the profile 3 s after the window closed.");
    }

    /// <summary>The teardown started: no more relaunches, and the shutdown is watched until the process returns.</summary>
    void IAppWindowOwner.TeardownStarted()
    {
        _shutdown = ShutdownWatch.Start(
            _title,
            _log,
            _automated,
            ShutdownHang.FirstPromptMilliseconds,
            ShutdownHang.AskAgainMilliseconds,
            request => WindowsPageHost.ShowShutdownPrompt(_title, _log, request),
            ProcessControl.ExitNow);
        _instance?.StopListening();
        CloseSecondaries();
    }

    /// <summary>The main window is gone: the loop ends once the app's other windows are gone too.</summary>
    void IAppWindowOwner.WindowDestroyed()
    {
        _mainDestroyed = true;
        QuitWhenDone();
    }

    /// <summary>At session end, the services are disposed while the window still holds <c>WM_ENDSESSION</c>.</summary>
    Task? IAppWindowOwner.SessionEnded() => Task.Run(Stop);

    /// <summary>The log file is closed before <c>WM_ENDSESSION</c> returns: queued lines are lost when Windows ends the process.</summary>
    void IAppWindowOwner.SessionEndLogged(TimeSpan limit)
    {
        // Windows may end the process once WM_ENDSESSION returns: the run ended as the user asked, not unexpectedly.
        _health.End();
        _log.Close(limit);
    }

    /// <summary>
    /// Before the start-up checks (plan section 3c): the app's identity to the OS, the browser opt-ins in force, each in
    /// the log, the WebView2 environment variables the app did not allow removed before the loader's first call, and the
    /// app's folder choices checked. Returns an exit code when the configuration stops the start.
    /// </summary>
    private int? Configure()
    {
        var builder = _app.Builder;
        _log.Info($"App id {_identity}, folder {_folders.DataRoot}");
        SetIdentity();
        if (builder.BrowserOptions.Active() is { Length: > 0 } active)
        {
            _log.Warn($"Browser opt-ins in force: {active}");
        }

        if (builder.BrowserOptions.Acceleration != HardwareAcceleration.Auto)
        {
            _log.Info($"HardwareAcceleration({builder.BrowserOptions.Acceleration}) is for Linux; Windows ignores it.");
        }

        BrowserEnvironment.Filter(builder.BrowserOptions.EnvironmentOverrides, _log);
        if (SparFolders.ProfileProblem(builder.FolderOptions.ProfileFolder) is { } problem)
        {
            return StartupFailure.ReportConfiguration(problem, AppWindow.StartFailedExitCode, Startup);
        }

        return null;
    }

    /// <summary>
    /// The process's explicit AppUserModelID, the app id of this channel (decision "M1b's remaining questions without a
    /// spike"): the taskbar groups the app's windows by it, a Development build apart from an installed one, and
    /// WebView2 looks an administrator's policies up by it. It registers nothing with the system. Windows takes at most
    /// 128 characters; the build caps an app id at 116, so even its Development id fits, and this check only guards a
    /// catalog built without Spar's build steps. A packaged process (the MSIX) keeps the AppUserModelID Windows gave it,
    /// <c>PackageFamilyName!App</c>: its Start entry, its taskbar button and its toasts belong to that one.
    /// </summary>
    private void SetIdentity()
    {
        if (Registration.RegistryRegistrationStore.PackagedAppUserModelId() is { } packaged)
        {
            _log.Info($"AppUserModelID {packaged}, the package's own.");
            return;
        }

        if (_identity.Length > MaxAppUserModelId || PInvoke.SetCurrentProcessExplicitAppUserModelID(_identity).Failed)
        {
            _log.Warn("AppUserModelID not set: the app id is too long or was refused.");
        }
    }

    /// <summary>
    /// Plan section 3's order: Windows, then single instance (before anything touches the data folder's browser
    /// profile, and before the slower Runtime check, so a relaunch hands over at once), then the Runtime.
    /// </summary>
    private int CheckThenRun()
    {
        if (Prerequisites.CheckWindows() is { } oldWindows)
        {
            return StartupFailure.Report(oldWindows, Startup);
        }

        var builder = _app.Builder;
        var claim = SingleInstance.Claim(_folders.DataRoot, new Relaunch(builder.Args, Environment.CurrentDirectory), _log);
        if (claim.Problem is { } unreachable)
        {
            return StartupFailure.Report(unreachable, Startup);
        }

        if (claim.Instance is null)
        {
            _log.Step("exit 0 (handed to the running instance)");
            return 0;
        }

        _instance = claim.Instance;
        _log.Phase("single instance");

        // The holder of the lock rotates the log, and turns the previous run's mark into its crash record if it never ended.
        _log.File?.AllowRotation();
        _health.Begin(_log.RunId);

        // What a crash or a killed session left of the folders the app removes at exit (this run's log stays).
        if (_folders.RemovedOnExit.Count > 0)
        {
            FolderRemoval.Remove(_folders, includeLogs: false, _log.Warn);
        }

        if (CreateProfileFolder() is { } unusableProfile)
        {
            return StartupFailure.ReportConfiguration(unusableProfile, AppWindow.StartFailedExitCode, Startup);
        }

        if (Prerequisites.CheckRuntime(out var engine) is { } runtime)
        {
            return StartupFailure.Report(runtime, Startup);
        }

        _health.EngineVersion = engine is null ? null : "WebView2 Runtime " + engine;

        _log.Phase("prerequisites checked");

        // Before anything reads the app's data: a newer version's data stops the start (exit 12).
        var upgrade = AppUpgrade.Check(builder, _app.Catalog.AppVersion, _folders.DataRoot, _log.Info, _log.Warn);
        if (upgrade.Refusal is { } newerData)
        {
            return StartupFailure.Report(newerData, Startup);
        }

        if (DevServer.DevServerSettings.IsSupported && StartDevServer() is { } noNode)
        {
            return StartupFailure.Report(noNode, Startup);
        }

        var theme = WindowTheme.Read(builder.MainWindow, _folders.DataRoot);
        if (Spar.Devtools.SparDevtools.IsSupported)
        {
            // Before the services are built on the pool: the merged log is one of the app's logger providers.
            _devtools = Spar.Devtools.DevtoolsHost.Prepare(builder.Services, "windows");
        }

        if (builder.TrayOptions is not null)
        {
            // A Development build's icon is its own, by the executable's path: it never takes the installed app's entry.
            var executable = SparDevelopment.IsSupported || SparTestSession.IsSupported ? Environment.ProcessPath : null;
            _tray = new WindowsTray(builder.AppId, executable, _log);
        }

        var built = Task.Run(() => upgrade.Build(() => Build(_folders)));
        _built = built;

        // An upgrade runs before any window: the services and the app's hook first, the window after.
        if (upgrade.WaitWhenDue(built) is { } failedUpgrade)
        {
            // The upgrade disposed the services, which Stop must not reach; the development server and devtools stop as at
            // any exit.
            _running = null;
            Stop();
            return StartupFailure.Report(failedUpgrade, Startup);
        }

        _windowSet = new AppWindowSet(builder, this, message => _log.Warn(message))
        {
            Placements = PlacementStore.Open(_folders.DataRoot, message => _log.Warn(message)),
        };
        _window = new AppWindow(_app, _log, _automated, _title, _profile, _hangHook, this, windows: _windowSet)
        {
            Family = _family,
            Processes = _processes,
        };
        _family.Add(_window);
        if (Spar.Devtools.SparDevtools.IsSupported && _devtools is { } devtools)
        {
            _window.UseDevtools(devtools);
            devtools.EndSession = _window.RequestSessionEnd;
        }

        if (DevServer.DevServerSettings.IsSupported && _devServer is not null)
        {
            _window.UseDevServer(_devServer);
        }

        // A WinExe app has no console: in a Development build it attaches to its parent's, when it has one, so the Ctrl+C
        // dotnet watch sends before a restart (or a terminal's) closes the window as its close button does.
        var window = _window;
        using var console = SparDevelopment.IsSupported ? ConsoleInterrupt.Listen(_log, window.CloseFromConsole) : null;
        UiThread.Run(theme.Background.ColorRef, _window.Report, ui => Start(ui, theme, built));

        Stop();
        var exitCode = _window.ExitCode;
        _log.Step($"exit {exitCode}");
        return exitCode;
    }

    /// <summary>
    /// A Debug build's development server (plan section 4): found, reused or started beside the services and the window.
    /// Starting one needs Node and npm, which are checked first; without them the app stops with exit code 3.
    /// </summary>
    private StartupProblem? StartDevServer()
    {
        if (DevServer.DevServerSettings.Read() is not { } settings)
        {
            return null;
        }

        if (settings.Url is null && DevServer.DevServerLauncher.CheckNode() is { } noNode)
        {
            return noNode;
        }

        _devServer = DevServer.DevServerSession.Start(settings, _log);
        return null;
    }

    /// <summary>
    /// Creates the browser profile's folder before the environment exists, once this process holds the single
    /// instance. WebView2 reports a folder it cannot create as a failed controller, which would read as a broken Runtime
    /// (exit 5, "install it again"); a folder problem is the app's configuration (exit 70) and names the folder.
    /// </summary>
    private string? CreateProfileFolder()
    {
        try
        {
            Directory.CreateDirectory(_folders.Profile);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"The browser profile folder '{_folders.Profile}' cannot be created: {exception.Message}";
        }
    }

    /// <summary>Builds the app's services on the thread pool while the window and the WebView start.</summary>
    private SparRunningApp Build(SparFolders folders)
    {
        var builder = _app.Builder;
        // The profile folders no file grant may reach, with the folder in use once the environment exists.
        builder.Services.AddSingleton(_profile);

        // The app's loggers write to the file the host opened at its start; the host closes it at process exit.
        Func<LogFile>? file = _log.File is { } opened ? () => opened : null;
        // The OS services the app may inject, before Spar's own fallbacks; an app's own registration wins over both.
        builder.Services.TryAddSingleton<IClipboard>(new WindowsClipboard());
        builder.Services.TryAddSingleton<ICredentialStore>(new WindowsCredentials(builder.AppId, builder.CredentialOptions.IsRoaming));
        builder.Services.TryAddSingleton<External.INativeShell>(_shell);
        builder.Services.TryAddSingleton<External.IFileDanger>(_shell);
        if (_tray is not null)
        {
            builder.Services.TryAddSingleton<TrayIcons.INativeTray>(_tray);
        }

        builder.Services.TryAddSingleton(_health);
        builder.Services.TryAddSingleton<Machine.INativePower>(new SystemServices.WindowsPower(_log));
        builder.Services.TryAddSingleton<Machine.IEngineProcesses>(_processes);
        builder.Services.TryAddSingleton(RegistrationStore);
        AddNotifications(builder.Services);

        SparLogging.Add(builder.Services, _levels!, file, ownsFile: false);
        SparRunningApp.AddSparServices(builder.Services, _app.Catalog, folders, builder.BridgeOptions.Freeze());
        if (SparDevelopment.IsSupported)
        {
            DevelopmentTriggers.AddSlowDisposal(builder.Services, _log);
        }

        var devtools = Spar.Devtools.SparDevtools.IsSupported ? _devtools : null;
        var running = SparRunningApp.Build(builder.Services, _app.Catalog, folders);
        if (SparDevelopment.IsSupported)
        {
            DevelopmentTriggers.CreateSlowDisposal(running.Services);
        }

        _log.UseAppLogging(running.Services);
        _network = SystemServices.WindowsNetwork.Start(running.Services.GetRequiredService<Machine.SparNetworkStatus>(), _log);
        _log.Phase("services built");
        _running = running;
        if (Spar.Devtools.SparDevtools.IsSupported)
        {
            devtools?.Start(running, _log.RunId, _log.Logger);
        }

        _relaunches.Start(running.Services);
        _relaunches.AddFirstLaunch(builder.Args, Environment.CurrentDirectory);

        // The bare executable's own registration settles on the thread pool; a failure is logged there.
        _ = running.Services.GetRequiredService<Spar.Registration.AppRegistration>().StartAsync();
        StartNotifications(running);
        return running;
    }

    /// <summary>On the UI thread: the stall probe, the window, then the relaunch pipe.</summary>
    private void Start(UiThread ui, WindowTheme theme, Task<SparRunningApp> built)
    {
        _ui = ui;
        if (_app.Builder.DiagnosticsOptions.CreateStallProbe(_log.Logger) is { } probe)
        {
            ui.UseProbe(probe);
            _log.Info("UI-thread stall probe on.");
        }

        _tray?.Attach(ui);
        _systemEvents = SystemServices.SystemEventWindow.Create(
            ui, _log, () => built.IsCompletedSuccessfully ? built.Result.Services.GetService<Machine.SystemEventHub>() : null);
        _window!.Start(ui, theme, built);

        // The icon once the services exist; a failed build leaves the window's own report to the user.
        _ = built.ContinueWith(
            task => task.Result.Services.GetRequiredService<TrayIcons.SparTray>().Start(),
            CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        _instance?.Listen(OnRelaunch, _log);

        // Links and files wait for the main window's first ready page (docs/app-model.md 3.24); the event is the UI thread's.
        _ = _window!.Bridge.ContinueWith(
            task => ui.Post(() => WatchFirstReady(task.Result)),
            CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
    }

    /// <summary>On the UI thread: lets the queued links and files through once the main window's page is ready.</summary>
    private void WatchFirstReady(WebViewBridge bridge)
    {
        bridge.DocumentReady += _relaunches.PageReady;
        if (bridge.HasReadyDocument)
        {
            _relaunches.PageReady();
        }
    }

    /// <summary>
    /// A later launch's arguments, on the pipe's task (decision "The relaunch handler"): the window is shown and focused
    /// on the UI thread, then the relaunch joins the handler's queue. True acknowledges it; a closing app refuses it.
    /// </summary>
    private bool OnRelaunch(Relaunch relaunch)
    {
        var ui = _ui;
        var window = _window;
        if (ui is null || window is null || window.IsClosing)
        {
            return false;
        }

        ui.Post(() =>
        {
            if (window.IsClosing)
            {
                return;
            }

            window.BringForward(relaunch.Arguments.Count);
            _relaunches.TryAdd(relaunch);
        });
        return true;
    }

    /// <summary>
    /// After the window is gone: relaunches, the hang hook, the window's bridge and logs, then the app's services. Runs
    /// once, from the process's main thread once the window's thread has ended, or earlier at session end.
    /// </summary>
    private void Stop()
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            return;
        }

        // The icon first, on every way out: a close, Quit, the session's end and Ctrl+C all end here.
        _running?.Services.GetService<TrayIcons.SparTray>()?.Stop();
        StopNotifications();

        try
        {
            // The window's thread has ended or holds WM_ENDSESSION while it pumps, so waiting here blocks nothing.
            if (!_relaunches.StopAsync().Wait(RelaunchSettleMilliseconds))
            {
                _log.Warn("A relaunch handler was still running at exit.");
            }

            if (!_hangHook.StopAsync(TimeSpan.FromMilliseconds(HookSettleMilliseconds)).GetAwaiter().GetResult())
            {
                _log.Warn("The page hang hook was still running at exit: its token was cancelled.");
            }

            _window?.StopAsync().GetAwaiter().GetResult();
            if (Spar.Devtools.SparDevtools.IsSupported)
            {
                _devtools?.StopAsync().AsTask().GetAwaiter().GetResult();
            }

            // The development server's output stops before the services, whose logging it writes through.
            if (DevServer.DevServerSettings.IsSupported)
            {
                _devServer?.Dispose();
            }

            _network?.Dispose();
            _running?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _log.Step("services disposed");
        }
        catch (Exception exception)
        {
            _log.Error("The app's services did not stop cleanly", exception);
        }
    }

    /// <summary>How long the process ran before the host started, from the process's creation time.</summary>
    private static unsafe double ProcessAgeMilliseconds()
    {
        FILETIME created, exited, kernel, user;
        if (!PInvoke.GetProcessTimes(PInvoke.GetCurrentProcess(), &created, &exited, &kernel, &user))
        {
            return double.NaN;
        }

        PInvoke.GetSystemTimePreciseAsFileTime(out var now);
        return (Ticks(now) - Ticks(created)) / (double)TimeSpan.TicksPerMillisecond;
    }

    private static long Ticks(FILETIME time) => ((long)(uint)time.dwHighDateTime << 32) | (uint)time.dwLowDateTime;
}

/// <summary>
/// The Windows host as Spar's generated code creates it (<see cref="ISparHost"/>): one window, its WebView and the
/// app's backend. Apps never reference it; Spar.Sdk adds it for <c>SparPlatforms</c> that include windows. In a test
/// process it also opens the app's window for the test host's <c>Window</c> surface (plan section 5, level 5).
/// </summary>
[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
public sealed class SparWindowsHost : ISparHost, ISparTestWindowHost, External.IShellHost
{
    private readonly WindowsShell _shell = new();

    External.IFileDanger External.IShellHost.FileDanger => _shell;

    External.INativeShell External.IShellHost.NativeShell => _shell;

    public int Run(SparApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return new WindowsApp(app).Run();
    }

    ISparTestWindow ISparTestWindowHost.Open(SparApp app, SparRunningApp running, SparTestWindowRequest request) =>
        Testing.TestWindow.Open(app, running, request);
}
