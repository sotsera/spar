using System.Diagnostics;
using Spar.Testing;

namespace Spar.WindowTests;

/// <summary>
/// Notifications on Linux outside a Flatpak (<c>docs/app-model.md</c> 3.26; decision "The registration spike's
/// proposals", item 9), on WindowHost's Production executable: a fake notification server owns
/// <c>org.freedesktop.Notifications</c> on a private session bus, says what <c>Notify</c> got, and sends a click back as a
/// real server does (the activation token, then <c>ActionInvoked</c>, to the app alone). The page's button shows the
/// notification; a later one with the same id replaces it; a click on the body or the button reaches
/// <c>spar.OnNotification</c>, which WindowHost logs; a click Spar did not send, or on a notification it did not show,
/// is dropped. A real desktop's server (dunst) is the exit's container lane.
/// </summary>
[Trait("Surface", "BlackBox")]
[Trait("OS", "Linux")]
public sealed class LinuxNotificationTests
{
    private const string Shown =
        "title=Window host body=Click me, or my button. actions=default|Window host|id=hello&button=open|Open entry=com.example.tests.WindowHost app=";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_notification_is_shown_replaced_and_clicked_through_the_notification_server()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The notification server is Linux's; Windows' toasts are checked in Windows Sandbox.");
        WindowSupport.SkipUnlessBlackBox();
        Assert.SkipUnless(File.Exists("/usr/bin/dbus-daemon") && File.Exists("/usr/bin/python3"), "Needs dbus-daemon and python3 with GObject introspection.");
        using var server = FakeServer.Start();
        await using var app = await SparBlackBox.LaunchAsync(Projects.WindowHost, o => o.SessionBus = server.Address, Token);
        await BlackBoxLog.UntilLoggedAsync(app, "Notifications: through the notification server", Token);

        await ShowAsync(app);
        server.Expect("notify id=1 replaces=0 " + Shown);
        server.Send("click 1 default");
        await BlackBoxLog.UntilLoggedAsync(app, "window host notification: hello/- first=False", Token);

        // The same id again replaces the one shown; its button's click names both ids.
        await ShowAsync(app);
        server.Expect("notify id=1 replaces=1 " + Shown);
        server.Send("click 1 id=hello&button=open");
        await BlackBoxLog.UntilLoggedAsync(app, "window host notification: hello/open first=False", Token);

        // A key Spar did not send is dropped; so is a click on a notification this process never showed.
        server.Send("click 1 id=other&button=open");
        await BlackBoxLog.UntilLoggedAsync(app, "A notification's click was dropped: its action is not one Spar sent.", Token);
        server.Send("click 9 default");

        // Once the server closed it, the next one is new.
        server.Send("closed 1");
        server.Expect("closed 1");
        await ShowAsync(app);
        server.Expect("notify id=2 replaces=0 " + Shown);

        var log = await BlackBoxLog.ReadAsync(app, Token);
        Assert.Equal(2, log.Split("window host notification: ").Length - 1);
        Assert.Contains("Notifications: the server shows actions, markup.", log, StringComparison.Ordinal);
        Assert.Equal(0, await app.CloseAsync(Token));
        Results.Append("notifications.txt", "Linux: Notify with the desktop entry and the button as an action, replaced by id; body and button clicks reached OnNotification; a foreign key and an unknown id dropped");
    }

    /// <summary>The page's button shows the notification; the page reports the call's success.</summary>
    private static async Task ShowAsync(SparBlackBoxApp app)
    {
        await app.Window.GetByText("Notification: ").WaitForAsync(new() { State = SparWaitForState.Attached });
        await app.Window.GetByRole(SparRole.Button, new() { Name = "Show a notification", Exact = true }).InvokeAsync();
        await app.Window.GetByText("Notification: shown", new() { Exact = true }).WaitForAsync(new() { State = SparWaitForState.Attached });
    }

    /// <summary>
    /// A private session bus with a fake notification server, in Python with GObject introspection. Its input takes
    /// <c>click ID KEY</c> (an activation token, then <c>ActionInvoked</c>, sent to the app that showed it) and
    /// <c>closed ID</c> (<c>NotificationClosed</c>); its output says <c>notify id=… replaces=… title=… body=… actions=…
    /// entry=… app=…</c> for each <c>Notify</c> and <c>closed ID</c>.
    /// </summary>
    private sealed class FakeServer : IDisposable
    {
        private const string Script = """
            import os
            from gi.repository import Gio, GLib
            SERVER = '<node><interface name="org.freedesktop.Notifications"><method name="GetCapabilities"><arg type="as" direction="out"/></method><method name="Notify"><arg type="s" direction="in"/><arg type="u" direction="in"/><arg type="s" direction="in"/><arg type="s" direction="in"/><arg type="s" direction="in"/><arg type="as" direction="in"/><arg type="a{sv}" direction="in"/><arg type="i" direction="in"/><arg type="u" direction="out"/></method><method name="CloseNotification"><arg type="u" direction="in"/></method><method name="GetServerInformation"><arg type="s" direction="out"/><arg type="s" direction="out"/><arg type="s" direction="out"/><arg type="s" direction="out"/></method></interface></node>'
            PATH = '/org/freedesktop/Notifications'
            NAME = 'org.freedesktop.Notifications'
            state = {'next': 0, 'senders': {}, 'input': b''}
            def say(text):
                print(text, flush=True)
            def emit(id, signal, value):
                bus.emit_signal(state['senders'].get(id), PATH, NAME, signal, value)
            def call(conn, sender, path, iface, method, params, invocation):
                if method == 'GetCapabilities':
                    invocation.return_value(GLib.Variant('(as)', (['body', 'body-markup', 'actions'],)))
                elif method == 'GetServerInformation':
                    invocation.return_value(GLib.Variant('(ssss)', ('fake', 'spar', '1', '1.2')))
                elif method == 'CloseNotification':
                    (id,) = params.unpack()
                    invocation.return_value(None)
                    emit(id, 'NotificationClosed', GLib.Variant('(uu)', (id, 3)))
                    say('close %d' % id)
                else:
                    app, replaces, icon, title, body, actions, hints, timeout = params.unpack()
                    if replaces == 0:
                        state['next'] += 1
                        id = state['next']
                    else:
                        id = replaces
                    state['senders'][id] = sender
                    invocation.return_value(GLib.Variant('(u)', (id,)))
                    say('notify id=%d replaces=%d title=%s body=%s actions=%s entry=%s app=%s' % (id, replaces, title, body, '|'.join(actions), hints.get('desktop-entry', ''), app))
            def command(words):
                id = int(words[1])
                if words[0] == 'click':
                    emit(id, 'ActivationToken', GLib.Variant('(us)', (id, 'token-%d' % id)))
                    emit(id, 'ActionInvoked', GLib.Variant('(us)', (id, words[2])))
                elif words[0] == 'closed':
                    emit(id, 'NotificationClosed', GLib.Variant('(uu)', (id, 2)))
                    say('closed %d' % id)
                bus.flush_sync(None)
            def lines(source, condition):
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
            bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)
            bus.register_object(PATH, Gio.DBusNodeInfo.new_for_xml(SERVER).interfaces[0], call, None, None)
            Gio.bus_own_name_on_connection(bus, NAME, Gio.BusNameOwnerFlags.NONE, lambda *a: say('ready'), None)
            GLib.io_add_watch(0, GLib.IO_IN | GLib.IO_HUP, lines)
            loop = GLib.MainLoop()
            loop.run()
            """;

        private readonly Process _daemon;
        private readonly Process _python;
        private readonly SystemServicesBlackBoxTests.OutputLines _output;

        private FakeServer(Process daemon, string address, Process python)
        {
            _daemon = daemon;
            Address = address;
            _python = python;
            _output = new SystemServicesBlackBoxTests.OutputLines(python.StandardOutput);
        }

        /// <summary>The private session bus's address, for the black box's session bus.</summary>
        public string Address { get; }

        public static FakeServer Start()
        {
            var daemon = Process.Start(new ProcessStartInfo("dbus-daemon", ["--session", "--nofork", "--print-address=1"])
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
            })!;
            var address = daemon.StandardOutput.ReadLine();
            Assert.False(string.IsNullOrEmpty(address), "dbus-daemon gave no address.");

            var start = new ProcessStartInfo("python3", ["-I", "-c", Script])
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
            };
            start.Environment["DBUS_SESSION_BUS_ADDRESS"] = address;
            var fake = new FakeServer(daemon, address!, Process.Start(start)!);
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
            _daemon.Kill();
            _daemon.WaitForExit();
            _daemon.Dispose();
        }
    }
}
