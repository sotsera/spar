using System.Diagnostics;
using Spar.Testing;

namespace Spar.WindowTests;

/// <summary>
/// M3f's power and session events, keeping awake and network status from the real sources, on WindowHost's Production
/// executable (decision "M3f's decide-first questions", items 6, 7 and 11, and "M3f: the system-services spike's
/// proposals", items 3 to 5). On Windows the test posts the messages Windows sends to the app's hidden top-level window
/// (lock, unlock, suspend and the two resumes), which changes nothing on the machine; real sleep is a check that needs
/// the user at the PC. On Linux a fake logind owns <c>org.freedesktop.login1</c> on a private system bus and a fake
/// desktop portal joins the app's own session bus (<see cref="FakeSystem"/>). Each event reaches the log and the page;
/// keeping awake shows in the log (on Windows a power request, which <c>powercfg /requests</c> lists as an administrator)
/// and, on Linux, at the fakes; and the network monitor reports at start.
/// </summary>
[Trait("Surface", "BlackBox")]
public sealed class SystemServicesBlackBoxTests
{
    private const string EventWindowTitle = "Spar system events";

    // WM_POWERBROADCAST with PBT_APMSUSPEND, PBT_APMRESUMESUSPEND and PBT_APMRESUMEAUTOMATIC; WM_WTSSESSION_CHANGE with
    // WTS_SESSION_LOCK and WTS_SESSION_UNLOCK.
    private const uint PowerBroadcast = 0x0218;
    private const uint ApmSuspend = 0x0004;
    private const uint ApmResumeSuspend = 0x0007;
    private const uint ApmResumeAutomatic = 0x0012;
    private const uint SessionChange = 0x02B1;
    private const uint SessionLock = 0x7;
    private const uint SessionUnlock = 0x8;

    /// <summary>The page's System section is at its end, below the window: its lines are read from the tree, not on screen.</summary>
    private static SparWaitForOptions Attached => new() { State = SparWaitForState.Attached };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("OS", "Windows")]
    public async Task The_hidden_windows_messages_become_events_and_keeping_awake_makes_a_power_request()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The hidden window is Windows' source; Linux's is logind (the Linux variant).");
        WindowSupport.SkipUnlessBlackBox();
        await using var app = await SparBlackBox.LaunchAsync(Projects.WindowHost, cancellationToken: Token);
        await WaitForLogAsync(app, "system events: sleep and wake, lock and unlock");

        // Lock and unlock, then a sleep with both resume messages: one Resumed for the wake.
        await PostAsync(app, SessionChange, SessionLock);
        await PostAsync(app, SessionChange, SessionUnlock);
        await PostAsync(app, PowerBroadcast, ApmSuspend);
        await PostAsync(app, PowerBroadcast, ApmResumeAutomatic);
        await PostAsync(app, PowerBroadcast, ApmResumeSuspend);

        await app.Window.GetByText("System events: locked, unlocked, suspending, resumed", new() { Exact = true }).WaitForAsync(Attached);
        await WaitForLogAsync(app, "System event: resumed.");
        Assert.Single(EventLines(app), line => line.EndsWith("System event: resumed.", StringComparison.Ordinal));

        await app.Window.GetByText("Not kept awake").WaitForAsync(Attached);
        await app.Window.GetByRole(SparRole.Button, new() { Name = "Keep awake", Exact = true }).InvokeAsync();
        await app.Window.GetByText("Kept awake", new() { Exact = true }).WaitForAsync(Attached);
        await WaitForLogAsync(app, "Keep awake: off (Window host test).");
        Assert.Contains("Keep awake: on (Window host test).", ReadLog(app), StringComparison.Ordinal);
        Assert.Matches(@"Network: (available|not available)(, metered)? \(level \d, cost \d\)\.", ReadLog(app));

        Assert.Equal(0, await app.CloseAsync(Token));
        Results.Append("system-events.txt", "Windows: posted lock, unlock, suspend, resume (twice); page and log each once; keep awake on and off");
    }

    [Fact]
    [Trait("OS", "Linux")]
    public async Task Loginds_signals_become_events_and_keeping_awake_takes_the_portal_or_logind()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "logind is Linux's source; Windows' is the hidden window (the Windows variant).");
        WindowSupport.SkipUnlessBlackBox();
        Assert.SkipUnless(File.Exists("/usr/bin/dbus-daemon") && File.Exists("/usr/bin/python3"), "Needs dbus-daemon and python3 with GObject introspection.");
        using var system = FakeSystem.Start();
        await using var app = await SparBlackBox.LaunchAsync(Projects.WindowHost, o =>
        {
            o.Environment["DBUS_SYSTEM_BUS_ADDRESS"] = system.Address;
            o.SessionBus = system.SessionAddress;
        }, Token);
        await WaitForLogAsync(app, "system events: sleep and wake, lock and unlock");
        system.Expect("inhibit sleep delay");

        // A sleep: the event, then the delay inhibitor let go; the wake takes it again.
        system.Send("sleep");
        system.Expect("released sleep");
        system.Send("wake");
        system.Expect("inhibit sleep delay");
        system.Send("lock");
        system.Send("unlock");
        await WaitForLogAsync(app, "System event: unlocked.");
        await app.Window.GetByText("System events: suspending, resumed, locked, unlocked", new() { Exact = true }).WaitForAsync(Attached);

        // The portal's name is the fake's, with no Inhibit yet (as a portal without that backend): logind's idle inhibitor,
        // held for the second the command takes.
        await app.Window.GetByText("Not kept awake").WaitForAsync(Attached);
        await app.Window.GetByRole(SparRole.Button, new() { Name = "Keep awake", Exact = true }).InvokeAsync();
        system.Expect("inhibit idle block Window host test");
        system.Expect("released idle");
        await WaitForLogAsync(app, "Keep awake: off (Window host test).");

        // With the portal: its Inhibit with the suspend flag and the reason, and its request closed.
        system.Send("portal");
        system.Expect("portal ready");
        await app.Window.GetByRole(SparRole.Button, new() { Name = "Keep awake", Exact = true }).InvokeAsync();
        system.Expect("portal inhibit 4 Window host test");
        system.Expect("portal closed");

        var log = ReadLog(app);
        Assert.Contains("through logind's idle inhibitor", log, StringComparison.Ordinal);
        Assert.Contains("Keep awake: on (Window host test), through the desktop portal.", log, StringComparison.Ordinal);
        Assert.Matches(@"Network: (available|not available)(, metered)?\.", log);
        Assert.Equal(0, await app.CloseAsync(Token));
        Results.Append("system-events.txt", "Linux: fake logind's sleep, wake, lock and unlock on the page; delay inhibitor released and taken again; keep awake through logind, then the portal");
    }

    [Fact]
    [Trait("OS", "Linux")]
    public async Task The_launcher_entry_shows_progress_and_a_count_once_a_desktop_file_is_installed()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The launcher entry is Linux's; Windows' taskbar button is checked in Windows Sandbox.");
        WindowSupport.SkipUnlessBlackBox();
        Assert.SkipUnless(File.Exists("/usr/bin/dbus-daemon") && File.Exists("/usr/bin/python3"), "Needs dbus-daemon and python3 with GObject introspection.");
        using var system = FakeSystem.Start();

        // The desktop file the entry names, in a data folder of the test's own put before the standard ones.
        var data = Directory.CreateTempSubdirectory("spar-launcher-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(data, "applications"));
            File.WriteAllText(Path.Combine(data, "applications", "com.example.tests.WindowHost.desktop"), "[Desktop Entry]\nType=Application\nName=Window host\nExec=false\n");
            await using var app = await SparBlackBox.LaunchAsync(Projects.WindowHost, o =>
            {
                o.Environment["DBUS_SYSTEM_BUS_ADDRESS"] = system.Address;
                o.Environment["XDG_DATA_DIRS"] = data + ":/usr/local/share:/usr/share";
                o.SessionBus = system.SessionAddress;
            }, Token);

            await app.Window.GetByText("Taskbar: unknown").WaitForAsync(Attached);
            // The page's two calls run side by side: the entry ends with both, whichever came first.
            await app.Window.GetByRole(SparRole.Button, new() { Name = "Show progress", Exact = true }).InvokeAsync();
            system.Expect("launcher application://com.example.tests.WindowHost.desktop count=3 progress=0.40 progress-visible=True urgent=False");
            await app.Window.GetByText("Taskbar: progress shown, available", new() { Exact = true }).WaitForAsync(Attached);

            await app.Window.GetByRole(SparRole.Button, new() { Name = "Pause on the taskbar", Exact = true }).InvokeAsync();
            system.Expect("launcher application://com.example.tests.WindowHost.desktop count=4 progress=0.60 progress-visible=True urgent=False");
            Assert.Equal(0, await app.CloseAsync(Token));
            Results.Append("system-events.txt", "Linux: the launcher entry's Update with 40 % and a count of 3, then paused at 60 % with 4, for an installed desktop file");
        }
        finally
        {
            Directory.Delete(data, recursive: true);
        }
    }

    [Fact]
    public async Task Resource_usage_counts_the_engines_processes_and_the_profile()
    {
        WindowSupport.SkipUnlessBlackBox();
        await using var app = await SparBlackBox.LaunchAsync(Projects.WindowHost, cancellationToken: Token);
        await app.Window.GetByText("Memory: not read").WaitForAsync(Attached);

        // The page shows what the subscription and the command answered; the app logs the same values, read here.
        await app.Window.GetByRole(SparRole.Button, new() { Name = "Show resources", Exact = true }).InvokeAsync();
        await app.Window.GetByText("Memory: counted").WaitForAsync(Attached);
        await app.Window.GetByText("Disk: profile").WaitForAsync(Attached);
        await WaitForLogAsync(app, "Resources: disk ");
        var log = ReadLog(app);
        var memoryLine = log.Split('\n').First(text => text.Contains("Resources: engine ", StringComparison.Ordinal)).TrimEnd('\r');
        var diskLine = log.Split('\n').First(text => text.Contains("Resources: disk ", StringComparison.Ordinal)).TrimEnd('\r');

        // WebView2 lists its browser and the page's renderer; WebKit runs the page in its web process beside the network
        // process. The parts are whole megabytes, rounded down, so the total is within 2 MB of their sum.
        var line = System.Text.RegularExpressions.Regex.Match(memoryLine, @"engine ([a-z, ]+); total (\d+) MB, engine (\d+) MB, app (\d+) MB");
        Assert.True(line.Success, memoryLine);
        var kinds = line.Groups[1].Value.Split(", ");
        Assert.All(OperatingSystem.IsWindows() ? ["browser", "renderer"] : new[] { "network", "renderer" }, kind => Assert.Contains(kind, kinds));
        var (total, engine, own) = (int.Parse(line.Groups[2].Value), int.Parse(line.Groups[3].Value), int.Parse(line.Groups[4].Value));
        Assert.True(engine > 0 && own > 0, memoryLine);
        Assert.InRange(total - engine - own, 0, 2);

        var sizes = System.Text.RegularExpressions.Regex.Match(diskLine, @"profile (\d+) kB, data (\d+) kB, cache (\d+) kB");
        Assert.True(sizes.Success, diskLine);
        Assert.True(int.Parse(sizes.Groups[1].Value) + int.Parse(sizes.Groups[3].Value) > 0, diskLine);

        Assert.Equal(0, await app.CloseAsync(Token));
        Results.Append("resource-usage.txt", $"{(OperatingSystem.IsWindows() ? "Windows" : "Linux")}: {memoryLine} | {diskLine}");
    }

    [Fact]
    [Trait("OS", "Linux")]
    public async Task Without_a_print_portal_print_show_is_unavailable_with_the_reason()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The print portal is Linux's; Windows' dialog is checked in Windows Sandbox.");
        WindowSupport.SkipUnlessBlackBox();
        await using var app = await SparBlackBox.LaunchAsync(Projects.WindowHost, cancellationToken: Token);
        await app.Window.GetByText("Printing: none").WaitForAsync(Attached);

        await app.Window.GetByRole(SparRole.Button, new() { Name = "Print the page", Exact = true }).InvokeAsync();
        await app.Window.GetByText("Printing: unavailable: no print portal").WaitForAsync(Attached);
        await app.Window.GetByRole(SparRole.Button, new() { Name = "Window print", Exact = true }).InvokeAsync();

        // Both reached the print service, which logged each: the page's call, then window.print().
        var started = Stopwatch.GetTimestamp();
        while (ReadLog(app).Split("Printing (print) in window main: unavailable (no print portal").Length - 1 < 2)
        {
            Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(15), "window.print() reached no print service:\n" + ReadLog(app));
            await Task.Delay(50, Token);
        }

        Assert.Equal(0, await app.CloseAsync(Token));
        Results.Append("printing.txt", "Linux: without a print portal, print.show() and window.print() unavailable with the reason, no dialog");
    }

    /// <summary>Posts to the app's hidden events window, from the fixture's thread on the app's desktop.</summary>
    private static async Task PostAsync(SparBlackBoxApp app, uint message, uint kind) =>
        Assert.True(await app.Automation.PostMessageAsync(app.ProcessId, EventWindowTitle, message, kind, Token), "The app's system events window was not found.");

    private static string[] EventLines(SparBlackBoxApp app) =>
        [.. ReadLog(app).Split('\n').Where(line => line.Contains("System event: ", StringComparison.Ordinal)).Select(line => line.TrimEnd('\r'))];

    private static async Task WaitForLogAsync(SparBlackBoxApp app, string text)
    {
        var started = Stopwatch.GetTimestamp();
        while (!ReadLog(app).Contains(text, StringComparison.Ordinal))
        {
            Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(15), $"The log has no '{text}' after 15 s:\n{ReadLog(app)}");
            await Task.Delay(50, Token);
        }
    }

    private static string ReadLog(SparBlackBoxApp app)
    {
        if (!File.Exists(app.LogFile))
        {
            return "";
        }

        using var stream = new FileStream(app.LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Two private buses served by one Python script: a fake logind on the system bus, and on the session bus the desktop
    /// portal's name, owned from the start so the session bus never starts a real portal, with its <c>Inhibit</c> only
    /// once asked. Its input takes <c>sleep</c>, <c>wake</c>, <c>lock</c>, <c>unlock</c> and <c>portal</c>; its output
    /// says what the app did: <c>inhibit WHAT MODE WHY</c>, <c>released WHAT</c> (the inhibitor's pipe closed),
    /// <c>portal ready</c>, <c>portal inhibit FLAGS REASON</c> and <c>portal closed</c>.
    /// </summary>
    private sealed class FakeSystem : IDisposable
    {
        private const string Script = """
            import os
            from gi.repository import Gio, GLib
            LOGIND = '<node><interface name="org.freedesktop.login1.Manager"><method name="Inhibit"><arg type="s" direction="in"/><arg type="s" direction="in"/><arg type="s" direction="in"/><arg type="s" direction="in"/><arg type="h" direction="out"/></method><method name="GetSessionByPID"><arg type="u" direction="in"/><arg type="o" direction="out"/></method><signal name="PrepareForSleep"><arg type="b"/></signal></interface></node>'
            SESSION = '<node><interface name="org.freedesktop.login1.Session"><property name="LockedHint" type="b" access="read"/></interface></node>'
            PORTAL = '<node><interface name="org.freedesktop.portal.Inhibit"><method name="Inhibit"><arg type="s" direction="in"/><arg type="u" direction="in"/><arg type="a{sv}" direction="in"/><arg type="o" direction="out"/></method></interface></node>'
            REQUEST = '<node><interface name="org.freedesktop.portal.Request"><method name="Close"/></interface></node>'
            SESSION_PATH = '/org/freedesktop/login1/session/_31'
            state = {'locked': False, 'requests': 0, 'names': 0, 'input': b''}
            def say(text):
                print(text, flush=True)
            def released(fd, condition, what):
                say('released ' + what)
                os.close(fd)
                return False
            def logind_call(conn, sender, path, iface, method, params, invocation):
                if method == 'GetSessionByPID':
                    invocation.return_value(GLib.Variant('(o)', (SESSION_PATH,)))
                    return
                what, who, why, mode = params.unpack()
                read_end, write_end = os.pipe()
                fds = Gio.UnixFDList.new()
                fds.append(write_end)
                os.close(write_end)
                invocation.return_value_with_unix_fd_list(GLib.Variant('(h)', (0,)), fds)
                GLib.io_add_watch(read_end, GLib.IO_HUP | GLib.IO_ERR, released, what)
                say(' '.join(['inhibit', what, mode, why]))
            def session_get(conn, sender, path, iface, prop):
                return GLib.Variant('b', state['locked'])
            def request_call(conn, sender, path, iface, method, params, invocation):
                invocation.return_value(None)
                say('portal closed')
            def portal_call(conn, sender, path, iface, method, params, invocation):
                window, flags, options = params.unpack()
                state['requests'] += 1
                request = '/org/freedesktop/portal/desktop/request/spar/t%d' % state['requests']
                conn.register_object(request, Gio.DBusNodeInfo.new_for_xml(REQUEST).interfaces[0], request_call, None, None)
                invocation.return_value(GLib.Variant('(o)', (request,)))
                say('portal inhibit %d %s' % (flags, options.get('reason', '')))
            def start_portal():
                session.register_object('/org/freedesktop/portal/desktop', Gio.DBusNodeInfo.new_for_xml(PORTAL).interfaces[0], portal_call, None, None)
                say('portal ready')
            def command(text):
                if text[0] in ('sleep', 'wake'):
                    system.emit_signal(None, '/org/freedesktop/login1', 'org.freedesktop.login1.Manager', 'PrepareForSleep', GLib.Variant('(b)', (text[0] == 'sleep',)))
                elif text[0] in ('lock', 'unlock'):
                    state['locked'] = text[0] == 'lock'
                    system.emit_signal(None, SESSION_PATH, 'org.freedesktop.DBus.Properties', 'PropertiesChanged',
                                       GLib.Variant('(sa{sv}as)', ('org.freedesktop.login1.Session', {'LockedHint': GLib.Variant('b', state['locked'])}, [])))
                elif text[0] == 'portal':
                    start_portal()
                system.flush_sync(None)
            def lines(source, condition):
                # Raw reads: several commands can come in one read, and a buffered readline would leave them unseen.
                data = os.read(0, 4096)
                if not data:
                    loop.quit()
                    return False
                state['input'] += data
                while b'\n' in state['input']:
                    text, state['input'] = state['input'].split(b'\n', 1)
                    if text.split():
                        command(text.decode().split())
                return True
            system = Gio.bus_get_sync(Gio.BusType.SYSTEM, None)
            system.register_object('/org/freedesktop/login1', Gio.DBusNodeInfo.new_for_xml(LOGIND).interfaces[0], logind_call, None, None)
            system.register_object(SESSION_PATH, Gio.DBusNodeInfo.new_for_xml(SESSION).interfaces[0], None, session_get, None)
            def acquired(*arguments):
                state['names'] += 1
                if state['names'] == 2:
                    say('ready')
            session = Gio.bus_get_sync(Gio.BusType.SESSION, None)
            def launcher(conn, sender, path, iface, signal, params):
                uri, props = params.unpack()
                say('launcher %s count=%d progress=%.2f progress-visible=%s urgent=%s' % (uri, props.get('count', 0), props.get('progress', 0.0), props.get('progress-visible', False), props.get('urgent', False)))
            session.signal_subscribe(None, 'com.canonical.Unity.LauncherEntry', 'Update', None, None, Gio.DBusSignalFlags.NONE, launcher)
            Gio.bus_own_name_on_connection(system, 'org.freedesktop.login1', Gio.BusNameOwnerFlags.NONE, acquired, None)
            Gio.bus_own_name_on_connection(session, 'org.freedesktop.portal.Desktop', Gio.BusNameOwnerFlags.NONE, acquired, None)
            GLib.io_add_watch(0, GLib.IO_IN | GLib.IO_HUP, lines)
            loop = GLib.MainLoop()
            loop.run()
            """;

        private readonly (Process Daemon, string Address) _system;
        private readonly (Process Daemon, string Address) _session;
        private readonly Process _python;
        private readonly OutputLines _output;

        private FakeSystem((Process, string) system, (Process, string) session, Process python)
        {
            _system = system;
            _session = session;
            _python = python;
            _output = new OutputLines(python.StandardOutput);
        }

        /// <summary>The private system bus's address, for the app's <c>DBUS_SYSTEM_BUS_ADDRESS</c>.</summary>
        public string Address => _system.Address;

        /// <summary>The private session bus's address, for the black box's session bus (its accessibility bus is started there).</summary>
        public string SessionAddress => _session.Address;

        public static FakeSystem Start()
        {
            var system = StartBus();
            var session = StartBus();
            var start = new ProcessStartInfo("python3", ["-I", "-c", Script])
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
            };
            start.Environment["DBUS_SYSTEM_BUS_ADDRESS"] = system.Address;
            start.Environment["DBUS_SESSION_BUS_ADDRESS"] = session.Address;
            var fake = new FakeSystem(system, session, Process.Start(start)!);
            fake.Expect("ready");
            return fake;
        }

        public void Send(string command)
        {
            _python.StandardInput.WriteLine(command);
            _python.StandardInput.Flush();
        }

        /// <summary>Waits up to 10 s for a line that starts with <paramref name="line"/>, skipping lines before it.</summary>
        public void Expect(string line) => _output.Expect(line, TimeSpan.FromSeconds(10));

        public void Dispose()
        {
            _python.StandardInput.Close();
            if (!_python.WaitForExit(2_000))
            {
                _python.Kill();
            }

            _python.Dispose();
            foreach (var daemon in new[] { _system.Daemon, _session.Daemon })
            {
                daemon.Kill();
                daemon.WaitForExit();
                daemon.Dispose();
            }
        }

        /// <summary>A bus of its own (<c>dbus-daemon --session</c>, which can start the session's services, such as the accessibility bus).</summary>
        private static (Process Daemon, string Address) StartBus()
        {
            var daemon = Process.Start(new ProcessStartInfo("dbus-daemon", ["--session", "--nofork", "--print-address=1"])
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
            })!;
            var address = daemon.StandardOutput.ReadLine();
            Assert.False(string.IsNullOrEmpty(address), "dbus-daemon gave no address.");
            return (daemon, address!);
        }
    }

    /// <summary>The script's output lines, read on a thread of their own so an expectation can time out.</summary>
    internal sealed class OutputLines
    {
        private readonly System.Collections.Concurrent.BlockingCollection<string> _lines = [];
        private readonly List<string> _seen = [];

        public OutputLines(StreamReader reader)
        {
            var thread = new Thread(() =>
            {
                while (reader.ReadLine() is { } line)
                {
                    _lines.Add(line);
                }

                _lines.CompleteAdding();
            }) { IsBackground = true, Name = "Fake system output" };
            thread.Start();
        }

        public void Expect(string expected, TimeSpan limit)
        {
            var started = Stopwatch.GetTimestamp();
            while (true)
            {
                var left = limit - Stopwatch.GetElapsedTime(started);
                if (left <= TimeSpan.Zero || !_lines.TryTake(out var line, left))
                {
                    Assert.Fail($"The fake never said '{expected}'; it said: {string.Join(" | ", _seen)}");
                    return;
                }

                _seen.Add(line);
                if (line.StartsWith(expected, StringComparison.Ordinal))
                {
                    return;
                }
            }
        }
    }
}
