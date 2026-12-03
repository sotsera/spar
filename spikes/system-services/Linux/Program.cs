// Spike (M3f): see ../RESULTS.md. Run by run.sh in Spar's Linux CI image.
//   SystemProbe print <out.json> <data folder>      window.print(), the print dialog, print to PDF with options
//   SystemProbe network <out.json> <data folder>    the page, GIO's network monitor and .NET, while the network is
//                                                   switched off and on (run under eng/linux-ci/network-switch.sh)
//   SystemProbe power <out.json>                    logind's sleep and lock signals and inhibitors, against the fake
//                                                   logind of fake-logind.py on the bus DBUS_SYSTEM_BUS_ADDRESS names
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using static SystemSpike.Native;

namespace SystemSpike;

internal static class Program
{
    private const ulong KeyReturn = 0xff0d;
    private const ulong KeyEscape = 0xff1b;
    private const ulong KeyAltP = 0x1_0070; // Alt+P: the dialog's Print button's mnemonic

    private static readonly ConcurrentQueue<Action> Work = new();
    private static readonly JsonArray PageEvents = [];
    private static readonly JsonObject Results = [];
    private static readonly List<double> LoopTicks = [];
    private static nint _loop;
    private static nint _window;
    private static nint _view;
    private static bool _handlePrintSignal;
    private static TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static TaskCompletionSource<string> _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>CLOCK_MONOTONIC in milliseconds, the clock fake-logind.py uses too.</summary>
    private static double Now => Math.Round(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency, 1);

    private static unsafe int Main(string[] args)
    {
        var mode = args[0];
        var output = args[1];
        if (mode == "power")
        {
            return Power(output);
        }

        var data = args[2];
        XInitThreads();
        if (gtk_init_check() == 0)
        {
            Console.Error.WriteLine("gtk_init_check failed");
            return 2;
        }

        _loop = g_main_loop_new(0, 0);
        g_timeout_add(10, &OnLoopTick, 0);
        var session = webkit_network_session_new(Path.Combine(data, "data"), Path.Combine(data, "cache"));
        OpenWindow(session);

        var worker = new Thread(() =>
        {
            try
            {
                (mode == "print" ? PrintAsync(data) : NetworkAsync()).GetAwaiter().GetResult();
            }
            catch (Exception error)
            {
                Results["error"] = error.ToString();
            }

            lock (PageEvents)
            {
                Results["pageEvents"] = PageEvents.DeepClone();
            }

            File.WriteAllText(output, Results.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            OnLoop(() => g_main_loop_quit(_loop));
        }) { IsBackground = true };
        worker.Start();
        g_main_loop_run(_loop);
        return 0;
    }

    // ---- Printing ---------------------------------------------------------------------------------------------

    private static async Task PrintAsync(string data)
    {
        await _ready.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await Task.Delay(500);

        // 1. window.print() with the view's default handling, and with the print signal taken (returning TRUE).
        Results["windowPrintDefault"] = await StepAsync(() => Eval("window.callPrint()"), KeyEscape, KeyDelay);
        _handlePrintSignal = true;
        Results["windowPrintHandled"] = await StepAsync(() => Eval("window.callPrint()"), 0, 0);
        _handlePrintSignal = false;

        // 2. Print to PDF with no dialog, with options.
        var pdf = new JsonObject();
        var cases = new (string Name, string Paper, int Orientation, double Margin, bool Background)[]
        {
            ("a4-portrait", "iso_a4", 0, 10, true),
            ("letter-landscape", "na_letter", 1, 10, true),
            ("a4-no-margins-no-background", "iso_a4", 0, 0, false),
        };
        foreach (var (name, paper, orientation, margin, background) in cases)
        {
            for (var run = 0; run < 3; run++)
            {
                var path = Path.Combine(data, $"pdf-{name}.pdf");
                File.Delete(path);
                var since = Now;
                _finished = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                await OnLoop(() => PrintToFile(path, paper, orientation, margin, background));
                var outcome = await _finished.Task.WaitAsync(TimeSpan.FromSeconds(30));
                pdf[$"{name}-{run}"] = new JsonObject
                {
                    ["outcome"] = outcome,
                    ["ms"] = Math.Round(Now - since, 1),
                    ["bytes"] = File.Exists(path) ? new FileInfo(path).Length : -1,
                    ["mediaBox"] = MediaBox(path),
                    ["loopGapMs"] = LoopGap(since),
                };
            }
        }

        Results["pdf"] = pdf;

        // 3. The print dialog from the host, dismissed and then accepted (Alt+P, its Print button).
        // GTK 4.14's asynchronous GtkPrintDialog: does it open without a nested loop, and how does Escape end it?
        _setupDone = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var setup = await StepAsync(() => SetupDialog(), KeyEscape, KeyDelay);
        setup["setupOutcome"] = await _setupDone.Task.WaitAsync(TimeSpan.FromSeconds(10));
        setup["setupMs"] = Math.Round(_setupAt - _setupStarted, 1);
        Results["gtkPrintDialogSetupEscape"] = setup;

        Results["dialogEscape"] = await StepAsync(() => RunDialog(), KeyEscape, KeyDelay);
        Results["dialogAltP"] = await StepAsync(() => RunDialog(), KeyAltP, KeyDelay);
        await Task.Delay(3000);
        Results["homeFilesAfterPrint"] = new JsonArray([.. Directory.EnumerateFiles(Environment.GetEnvironmentVariable("HOME")!, "*.pdf", SearchOption.AllDirectories).Select(f => (JsonNode)$"{f} {new FileInfo(f).Length}")]);

    }

    private static async Task<JsonObject> StepAsync(Action start, ulong key, int keyAfter)
    {
        var since = Now;
        int eventsBefore;
        lock (PageEvents)
        {
            eventsBefore = PageEvents.Count;
        }

        var result = new JsonObject();
        var returned = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
        Work.Enqueue(() =>
        {
            var callAt = Now;
            start();
            returned.TrySetResult(Now - callAt);
        });
        PumpSoon();
        if (key != 0)
        {
            await Task.Delay(keyAfter);
            result["returnedBeforeKey"] = returned.Task.IsCompleted;
            result["windowsAtKey"] = await ToplevelsAsync();
            await KeysAsync(key == KeyAltP ? [0xff54, KeyAltP] : [key]); // Down first: a printer chosen in the list
        }

        try
        {
            result["callMs"] = Math.Round(await returned.Task.WaitAsync(TimeSpan.FromSeconds(15)), 1);
        }
        catch (TimeoutException)
        {
            result["callMs"] = "no return within 15 s";
            result["windowsAfter"] = await ToplevelsAsync();
        }

        await Task.Delay(1500);
        result["loopGapMs"] = LoopGap(since);
        lock (PageEvents)
        {
            result["pageEvents"] = new JsonArray([.. PageEvents.Skip(eventsBefore).Select(e => e!.DeepClone())]);
        }

        result["dialogResponse"] = _lastResponse;
        result["printSignals"] = _printSignals;
        _lastResponse = null;
        return result;
    }

    private static readonly int KeyDelay = int.Parse(Environment.GetEnvironmentVariable("SPIKE_KEY_DELAY") ?? "4000");
    private static string? _lastResponse;
    private static int _printSignals;

    /// <summary>The GTK windows open now: title, visible and active.</summary>
    private static async Task<JsonArray> ToplevelsAsync()
    {
        var list = new JsonArray();
        var listed = OnLoop(() =>
        {
            var model = gtk_window_get_toplevels();
            var count = g_list_model_get_n_items(model);
            for (uint i = 0; i < count; i++)
            {
                var window = g_list_model_get_item(model, i);
                list.Add($"{Borrowed(gtk_window_get_title(window))} visible={gtk_widget_get_visible(window)} active={gtk_window_is_active(window)}");
                g_object_unref(window);
            }
        });
        if (await Task.WhenAny(listed, Task.Delay(3000)) != listed)
        {
            list.Add("(the main loop did not run the listing within 3 s)");
        }

        return list;
    }

    private static TaskCompletionSource<string> _setupDone = new();
    private static double _setupStarted;
    private static double _setupAt;
    private static nint _printDialog;

    private static unsafe void SetupDialog()
    {
        _setupStarted = Now;
        _printDialog = gtk_print_dialog_new();
        gtk_print_dialog_setup(_printDialog, _window, 0, &OnSetup, 0);
    }

    [UnmanagedCallersOnly]
    private static unsafe void OnSetup(nint source, nint result, nint data)
    {
        _setupAt = Now;
        nint error = 0;
        var setup = gtk_print_dialog_setup_finish(_printDialog, result, &error);
        var message = error == 0 ? "" : Borrowed(*(nint*)(error + 8));
        _setupDone.TrySetResult(setup != 0 ? "setup chosen" : $"no setup: {message}");
    }

    private static void RunDialog()
    {
        var operation = webkit_print_operation_new(_view);
        Connect(operation);
        var response = webkit_print_operation_run_dialog(operation, _window);
        var settings = webkit_print_operation_get_print_settings(operation);
        _lastResponse = $"{(response == 0 ? "print" : "cancel")} printer={Borrowed(gtk_print_settings_get_printer(settings))} uri={Borrowed(gtk_print_settings_get(settings, "output-uri"))}";
    }

    private static void PrintToFile(string path, string paper, int orientation, double margin, bool background)
    {
        webkit_settings_set_print_backgrounds(webkit_web_view_get_settings(_view), background ? 1 : 0);
        var operation = webkit_print_operation_new(_view);
        Connect(operation);
        var settings = gtk_print_settings_new();
        gtk_print_settings_set(settings, "printer", "Print to File");
        gtk_print_settings_set(settings, "output-file-format", "pdf");
        gtk_print_settings_set(settings, "output-uri", "file://" + path);
        var setup = gtk_page_setup_new();
        gtk_page_setup_set_paper_size(setup, gtk_paper_size_new(paper));
        gtk_page_setup_set_orientation(setup, orientation);
        gtk_page_setup_set_top_margin(setup, margin, 3);
        gtk_page_setup_set_bottom_margin(setup, margin, 3);
        gtk_page_setup_set_left_margin(setup, margin, 3);
        gtk_page_setup_set_right_margin(setup, margin, 3);
        webkit_print_operation_set_print_settings(operation, settings);
        webkit_print_operation_set_page_setup(operation, setup);
        webkit_print_operation_print(operation);
    }

    private static unsafe void Connect(nint operation)
    {
        g_signal_connect_data(operation, "finished", (nint)(delegate* unmanaged<nint, nint, void>)&OnFinished, 0, 0, 0);
        g_signal_connect_data(operation, "failed", (nint)(delegate* unmanaged<nint, nint, nint, void>)&OnFailed, 0, 0, 0);
    }

    [UnmanagedCallersOnly]
    private static void OnFinished(nint operation, nint data) => _finished.TrySetResult("finished");

    [UnmanagedCallersOnly]
    private static void OnFailed(nint operation, nint error, nint data) => _finished.TrySetResult("failed");

    [UnmanagedCallersOnly]
    private static int OnPrintSignal(nint view, nint operation, nint data)
    {
        _printSignals++;
        lock (PageEvents)
        {
            PageEvents.Add(new JsonObject { ["type"] = "host-print-signal", ["hostAt"] = Now, ["handled"] = _handlePrintSignal });
        }

        return _handlePrintSignal ? 1 : 0;
    }

    private static string MediaBox(string path)
    {
        if (!File.Exists(path))
        {
            return "";
        }

        var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(path));
        var index = text.IndexOf("/MediaBox", StringComparison.Ordinal);
        return index < 0 ? "?" : text.Substring(index, Math.Min(60, text.Length - index)).Split(']')[0] + "]";
    }

    // ---- Network ----------------------------------------------------------------------------------------------

    private static async Task NetworkAsync()
    {
        await _ready.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var events = new JsonArray();
        void Add(string type, JsonObject data)
        {
            data["type"] = type;
            data["at"] = Now;
            lock (events)
            {
                events.Add(data);
            }
        }

        var monitor = nint.Zero;
        await OnLoop(() => monitor = ConnectMonitor());
        _networkChanged = (available) => Add("gio-network-changed", new JsonObject { ["available"] = available });
        JsonObject Snapshot()
        {
            JsonObject? snapshot = null;
            OnLoop(() => snapshot = new JsonObject
            {
                ["gioAvailable"] = g_network_monitor_get_network_available(monitor) != 0,
                ["gioMetered"] = g_network_monitor_get_network_metered(monitor) != 0,
                ["gioConnectivity"] = g_network_monitor_get_connectivity(monitor),
                ["getIsNetworkAvailable"] = NetworkInterface.GetIsNetworkAvailable(),
            }).Wait();
            return snapshot!;
        }

        NetworkChange.NetworkAvailabilityChanged += (_, e) => Add("NetworkAvailabilityChanged", new JsonObject { ["available"] = e.IsAvailable });
        NetworkChange.NetworkAddressChanged += (_, _) => Add("NetworkAddressChanged", new JsonObject());
        Add("start", Snapshot());
        var fifo = Environment.GetEnvironmentVariable("SPAR_TEST_NETWORK_SWITCH")!;
        var stop = new CancellationTokenSource();
        var poll = Task.Run(async () =>
        {
            var last = "";
            while (!stop.IsCancellationRequested)
            {
                var now = Snapshot();
                var text = now.ToJsonString();
                if (text != last)
                {
                    Add("poll", now);
                    last = text;
                }

                await Task.Delay(100);
            }
        });

        await Task.Delay(3000);
        Add("switch", new JsonObject { ["to"] = "offline" });
        await File.WriteAllTextAsync(fifo, "offline\n");
        await Task.Delay(8000);
        Add("switch", new JsonObject { ["to"] = "online" });
        await File.WriteAllTextAsync(fifo, "online\n");
        await Task.Delay(8000);
        stop.Cancel();
        await poll;
        Results["host"] = events;
    }

    private static Action<bool>? _networkChanged;

    [UnmanagedCallersOnly]
    private static void OnNetworkChanged(nint monitor, int available, nint data) => _networkChanged?.Invoke(available != 0);

    // ---- Power: logind ----------------------------------------------------------------------------------------

    private static readonly JsonArray PowerEvents = [];
    private static nint _bus;
    private static int _sleepInhibitor = -1;

    private static unsafe int Power(string output)
    {
        nint error = 0;
        _bus = g_bus_get_sync(1, 0, &error); // G_BUS_TYPE_SYSTEM: DBUS_SYSTEM_BUS_ADDRESS when set
        PowerEvent("bus", new JsonObject { ["connected"] = _bus != 0 });
        _loop = g_main_loop_new(0, 0);

        g_dbus_connection_signal_subscribe(_bus, "org.freedesktop.login1", "org.freedesktop.login1.Manager", "PrepareForSleep", "/org/freedesktop/login1", null, 0, &OnPrepareForSleep, 0, 0);

        var pid = g_variant_new_uint32((uint)Environment.ProcessId);
        var reply = g_dbus_connection_call_sync(_bus, "org.freedesktop.login1", "/org/freedesktop/login1", "org.freedesktop.login1.Manager", "GetSessionByPID", Tuple(pid), g_variant_type_new("(o)"), 0, 5000, 0, &error);
        var sessionPath = Borrowed(g_variant_get_string(g_variant_get_child_value(reply, 0), 0))!;
        PowerEvent("session", new JsonObject { ["path"] = sessionPath });
        g_dbus_connection_signal_subscribe(_bus, "org.freedesktop.login1", "org.freedesktop.DBus.Properties", "PropertiesChanged", sessionPath, null, 0, &OnSessionProperties, 0, 0);

        _sleepInhibitor = Inhibit("sleep", "delay");
        var idle = Inhibit("idle", "block");
        PowerEvent("idle-inhibitor", new JsonObject { ["fd"] = idle });
        g_timeout_add(1500, &ReleaseIdle, idle);

        g_timeout_add(9000, &Quit, 0);
        g_main_loop_run(_loop);
        File.WriteAllText(output, new JsonObject { ["events"] = PowerEvents.DeepClone() }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    private static unsafe int Inhibit(string what, string mode)
    {
        nint error = 0;
        nint fds = 0;
        var parameters = Tuple(g_variant_new_string(what), g_variant_new_string("Spar spike"), g_variant_new_string("Saving the open pages"), g_variant_new_string(mode));
        var since = Now;
        var reply = g_dbus_connection_call_with_unix_fd_list_sync(_bus, "org.freedesktop.login1", "/org/freedesktop/login1", "org.freedesktop.login1.Manager", "Inhibit", parameters, g_variant_type_new("(h)"), 0, 5000, 0, &fds, 0, &error);
        if (reply == 0)
        {
            PowerEvent("inhibit-failed", new JsonObject { ["what"] = what });
            return -1;
        }

        var index = g_variant_get_handle(g_variant_get_child_value(reply, 0));
        var fd = g_unix_fd_list_get(fds, index, &error);
        if (Environment.GetEnvironmentVariable("SPIKE_KEEP_FD_LIST") != "1")
        {
            // g_unix_fd_list_get returns a duplicate: the list keeps the original open until it is freed, and
            // an inhibitor is released only once every copy is closed.
            g_object_unref(fds);
        }

        PowerEvent("inhibit", new JsonObject { ["what"] = what, ["mode"] = mode, ["fd"] = fd, ["ms"] = Math.Round(Now - since, 2) });
        return fd;
    }

    private static unsafe nint Tuple(params nint[] children)
    {
        fixed (nint* items = children)
        {
            return g_variant_new_tuple(items, (nuint)children.Length);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnPrepareForSleep(nint connection, nint sender, nint path, nint iface, nint signal, nint parameters, nint data)
    {
        var starting = g_variant_get_boolean(g_variant_get_child_value(parameters, 0)) != 0;
        PowerEvent("PrepareForSleep", new JsonObject { ["start"] = starting });
        if (starting && _sleepInhibitor >= 0)
        {
            // The app's handlers run here (a short save), then the delay inhibitor is released so sleep goes on.
            Thread.Sleep(50);
            close(_sleepInhibitor);
            _sleepInhibitor = -1;
            PowerEvent("sleep-inhibitor-released", []);
        }
        else if (!starting)
        {
            _sleepInhibitor = Inhibit("sleep", "delay");
        }
    }

    [UnmanagedCallersOnly]
    private static void OnSessionProperties(nint connection, nint sender, nint path, nint iface, nint signal, nint parameters, nint data)
    {
        var changed = g_variant_get_child_value(parameters, 1);
        var locked = g_variant_lookup_value(changed, "LockedHint", g_variant_type_new("b"));
        PowerEvent("PropertiesChanged", new JsonObject { ["lockedHint"] = locked == 0 ? null : g_variant_get_boolean(locked) != 0 });
    }

    [UnmanagedCallersOnly]
    private static int ReleaseIdle(nint fd)
    {
        close((int)fd);
        PowerEvent("idle-inhibitor-released", []);
        return 0;
    }

    [UnmanagedCallersOnly]
    private static int Quit(nint data)
    {
        g_main_loop_quit(_loop);
        return 0;
    }

    private static void PowerEvent(string type, JsonObject data)
    {
        data["type"] = type;
        data["at"] = Now;
        PowerEvents.Add(data);
    }

    // ---- The window -------------------------------------------------------------------------------------------

    private static unsafe void OpenWindow(nint session)
    {
        _window = gtk_window_new();
        gtk_window_set_default_size(_window, 900, 700);
        gtk_window_set_title(_window, "system spike");
        var manager = webkit_user_content_manager_new();
        webkit_user_content_manager_register_script_message_handler(manager, "probe", 0);
        g_signal_connect_data(manager, "script-message-received::probe", (nint)(delegate* unmanaged<nint, nint, nint, void>)&OnMessage, 0, 0, 0);
        _view = NewView(session, manager);
        g_object_unref(manager);
        g_signal_connect_data(_view, "print", (nint)(delegate* unmanaged<nint, nint, nint, int>)&OnPrintSignal, 0, 0, 0);
        gtk_window_set_child(_window, _view);
        var html = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "page.html")).Replace(
            "<script>",
            "<script>window.chrome = { webview: { postMessage: m => window.webkit.messageHandlers.probe.postMessage(m) } };\n");
        webkit_web_view_load_html(_view, html, "spar://app/");
        gtk_window_present(_window);
    }

    private static unsafe nint NewView(nint session, nint content)
    {
        var values = stackalloc GValue[2];
        values[0] = default;
        values[1] = default;
        fixed (byte* sessionName = "network-session\0"u8)
        fixed (byte* contentName = "user-content-manager\0"u8)
        {
            var names = stackalloc nint[2] { (nint)sessionName, (nint)contentName };
            g_value_init(&values[0], webkit_network_session_get_type());
            g_value_set_object(&values[0], session);
            g_value_init(&values[1], webkit_user_content_manager_get_type());
            g_value_set_object(&values[1], content);
            var view = g_object_new_with_properties(webkit_web_view_get_type(), 2, names, values);
            g_value_unset(&values[0]);
            g_value_unset(&values[1]);
            return view;
        }
    }

    private static void Eval(string script) => webkit_web_view_evaluate_javascript(_view, script, -1, 0, 0, 0, 0, 0);

    [UnmanagedCallersOnly]
    private static void OnMessage(nint manager, nint value, nint data)
    {
        var message = JsonNode.Parse(TakeString(jsc_value_to_string(value))!)!.AsObject();
        message["hostAt"] = Now;
        lock (PageEvents)
        {
            PageEvents.Add(message);
        }

        if ((string?)message["type"] == "ready")
        {
            _ready.TrySetResult();
        }
    }

    [UnmanagedCallersOnly]
    private static int OnLoopTick(nint data)
    {
        lock (LoopTicks)
        {
            LoopTicks.Add(Now);
        }

        return 1;
    }

    private static Task OnLoop(Action action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Work.Enqueue(() =>
        {
            try
            {
                action();
                done.SetResult();
            }
            catch (Exception error)
            {
                done.SetException(error);
            }
        });
        PumpSoon();
        return done.Task;
    }

    private static unsafe void PumpSoon() => g_idle_add(&Pump, 0);

    private static unsafe nint ConnectMonitor()
    {
        var monitor = g_network_monitor_get_default();
        g_signal_connect_data(monitor, "network-changed", (nint)(delegate* unmanaged<nint, int, nint, void>)&OnNetworkChanged, 0, 0, 0);
        return monitor;
    }

    [UnmanagedCallersOnly]
    private static int Pump(nint data)
    {
        while (Work.TryDequeue(out var action))
        {
            action();
        }

        return 0;
    }

    private static double LoopGap(double since)
    {
        lock (LoopTicks)
        {
            var ticks = LoopTicks.Where(t => t >= since).Prepend(since).Append(Now).ToList();
            var gaps = ticks.Zip(ticks.Skip(1), (a, b) => b - a).ToList();
            return gaps.Count == 0 ? -1 : Math.Round(gaps.Max(), 1);
        }
    }

    private static async Task KeysAsync(params ulong[] keysyms)
    {
        var display = XOpenDisplay(0);
        foreach (var keysym in keysyms)
        {
            var alt = (keysym & 0x1_0000) != 0;
            var altCode = XKeysymToKeycode(display, 0xffe9);
            var code = XKeysymToKeycode(display, keysym & 0xffff);
            if (alt)
            {
                XTestFakeKeyEvent(display, altCode, 1, 0);
            }

            XTestFakeKeyEvent(display, code, 1, 0);
            XTestFakeKeyEvent(display, code, 0, 0);
            if (alt)
            {
                XTestFakeKeyEvent(display, altCode, 0, 0);
            }

            XFlush(display);
            await Task.Delay(120);
        }
    }
}
