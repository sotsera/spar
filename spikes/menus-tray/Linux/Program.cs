// Spike (M3e, decision "M3e's decide-first questions", item 1): native popup menus and the browser's dialogs on
// WebKitGTK 6.0 and GTK 4. One window with a view. Measures:
// - a GtkPopoverMenu shown at the point of a real right click on the page (XTEST): the time from the page's
//   contextmenu event reaching the host to the popover's map, where it lands, which item real keys choose (a disabled
//   item and a submenu included), Escape, and a click outside;
// - alert, confirm and prompt answered later through the view's script-dialog signal: GtkAlertDialog for the first two
//   and a small GTK window with an entry for prompt, each answered with real keys;
// - throughout, whether the GLib loop keeps running (a 10 ms timer's largest gap) and whether the page does (its own
//   20 ms ticks).
//   Menus.Linux <results.json> <data folder>
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using static MenusSpike.Native;

namespace MenusSpike;

internal static class Program
{
    private const int GtkPosBottom = 3;
    private const ulong KeyDown = 0xff54;
    private const ulong KeyReturn = 0xff0d;
    private const ulong KeyEscape = 0xff1b;

    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly ConcurrentQueue<Action> Work = new();
    private static readonly ConcurrentQueue<JsonObject> Events = new();
    private static readonly JsonObject Results = [];
    private static readonly List<double> LoopTicks = [];
    private static nint _loop;
    private static nint _window;
    private static nint _view;
    private static nint _display;
    private static nint _popover;
    private static nint _pendingDialog;
    private static nint _promptWindow;
    private static nint _promptEntry;
    private static TaskCompletionSource<double> _frame = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static TaskCompletionSource<JsonObject> _menuShown = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static TaskCompletionSource<double> _menuClosed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static TaskCompletionSource<JsonObject> _dialogResult = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static TaskCompletionSource<double> _dialogShown = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static string? _chosen;
    private static double _contextAt;

    private static double Now => Clock.Elapsed.TotalMilliseconds;

    private static unsafe int Main(string[] args)
    {
        var output = args.Length > 0 ? args[0] : "results.json";
        var data = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "menus-spike");
        Results["windowManager"] = Environment.GetEnvironmentVariable("SPIKE_WM") ?? "none";
        var html = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "page.html"));

        XInitThreads();
        if (gtk_init_check() == 0)
        {
            Console.Error.WriteLine("gtk_init_check failed");
            return 2;
        }

        _display = XOpenDisplay(0);
        _loop = g_main_loop_new(0, 0);
        g_timeout_add(10, &OnLoopTick, 0);
        var session = webkit_network_session_new(Path.Combine(data, "data"), Path.Combine(data, "cache"));
        OpenWindow(session, html);

        var code = 1;
        var worker = new Thread(() =>
        {
            try
            {
                DriveAsync().GetAwaiter().GetResult();
                code = 0;
            }
            catch (Exception error)
            {
                Results["error"] = error.ToString();
            }

            var text = Results.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(output, text);
            Console.WriteLine(text);
            OnLoop(() => g_main_loop_quit(_loop));
        }) { IsBackground = true };
        worker.Start();
        g_main_loop_run(_loop);
        return code;
    }

    private static async Task DriveAsync()
    {
        Results["frameMs"] = await _frame.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await Task.Delay(500);

        var menus = new JsonArray();
        Results["menus"] = menus;
        for (var run = 0; run < 10; run++)
        {
            menus.Add(await MenuAsync($"keys-{run}", async () => await KeysAsync(KeyDown, KeyDown, KeyReturn)));
        }

        menus.Add(await MenuAsync("escape", async () => await KeysAsync(KeyEscape)));
        menus.Add(await MenuAsync("click-outside", async () =>
        {
            var outside = await RootPointAsync(150, 600);
            await ClickAsync(outside.X, outside.Y, 1);
        }));
        menus.Add(await MenuAsync("first-item", async () => await KeysAsync(KeyReturn)));
        menus.Add(await MenuAsync("near-corner", async () => await KeysAsync(KeyEscape), 860, 660));

        var dialogs = new JsonArray();
        Results["dialogs"] = dialogs;
        dialogs.Add(await DialogAsync("alert", async () => await KeysAsync(KeyReturn)));
        dialogs.Add(await DialogAsync("confirm", async () => await KeysAsync(KeyReturn)));
        dialogs.Add(await DialogAsync("confirm", async () => await KeysAsync(KeyEscape), "escape"));
        dialogs.Add(await DialogAsync("prompt", async () =>
        {
            await KeysAsync(0x61, 0x62, 0x63);
            await KeysAsync(KeyReturn);
        }, "typed abc"));
        dialogs.Add(await DialogAsync("prompt", async () => await KeysAsync(KeyEscape), "escape"));
    }

    // ---- The window and its view -------------------------------------------------------------------------------

    private static unsafe void OpenWindow(nint session, string html)
    {
        _window = gtk_window_new();
        gtk_window_set_default_size(_window, 900, 700);
        gtk_window_set_title(_window, "menus spike");
        var manager = webkit_user_content_manager_new();
        webkit_user_content_manager_register_script_message_handler(manager, "probe", 0);
        g_signal_connect_data(manager, "script-message-received::probe", (nint)(delegate* unmanaged<nint, nint, nint, void>)&OnMessage, 0, 0, 0);
        _view = NewView(session, manager);
        g_object_unref(manager);
        g_signal_connect_data(_view, "script-dialog", (nint)(delegate* unmanaged<nint, nint, nint, int>)&OnScriptDialog, 0, 0, 0);
        gtk_window_set_child(_window, _view);
        InstallActions();
        webkit_web_view_load_html(_view, html, "https://app.probe/index.html");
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

    [UnmanagedCallersOnly]
    private static void OnMessage(nint manager, nint value, nint data)
    {
        var message = JsonNode.Parse(TakeString(jsc_value_to_string(value))!)!.AsObject();
        var type = (string?)message["type"];
        message["at"] = Now;
        switch (type)
        {
            case "frame":
                _frame.TrySetResult(Now);
                break;
            case "contextmenu":
                // As menus.show would: the host gets the page's point and shows the native menu there, at once.
                _contextAt = Now;
                ShowMenu((int)(double)message["x"]!, (int)(double)message["y"]!);
                break;
            case "dialog-result":
                _dialogResult.TrySetResult(message);
                break;
        }

        Events.Enqueue(message);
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

    // ---- Popup menus -------------------------------------------------------------------------------------------

    private static readonly string[] ActionNames = ["copy", "disabled", "find", "refresh", "more"];

    private static unsafe void InstallActions()
    {
        var group = g_simple_action_group_new();
        for (var index = 0; index < ActionNames.Length; index++)
        {
            var action = g_simple_action_new(ActionNames[index], 0);
            g_signal_connect_data(action, "activate", (nint)(delegate* unmanaged<nint, nint, nint, void>)&OnAction, index, 0, 0);
            if (ActionNames[index] == "disabled")
            {
                g_simple_action_set_enabled(action, 0);
            }

            g_action_map_add_action(group, action);
            g_object_unref(action);
        }

        gtk_widget_insert_action_group(_view, "probe", group);
        g_object_unref(group);
    }

    [UnmanagedCallersOnly]
    private static void OnAction(nint action, nint parameter, nint data) => _chosen = ActionNames[(int)data];

    /// <summary>Copy row, a disabled item, Find table; a separator (a section); Refresh; a submenu with one item.</summary>
    private static nint MenuModel()
    {
        var menu = g_menu_new();
        var first = g_menu_new();
        g_menu_append(first, "Copy row", "probe.copy");
        g_menu_append(first, "Disabled item", "probe.disabled");
        g_menu_append(first, "Find table…", "probe.find");
        g_menu_append_section(menu, 0, first);
        var second = g_menu_new();
        g_menu_append(second, "Refresh", "probe.refresh");
        var sub = g_menu_new();
        g_menu_append(sub, "More item", "probe.more");
        g_menu_append_submenu(second, "More", sub);
        g_menu_append_section(menu, 0, second);
        g_object_unref(first);
        g_object_unref(second);
        g_object_unref(sub);
        return menu;
    }

    private static unsafe void ShowMenu(int x, int y)
    {
        var model = MenuModel();
        _popover = gtk_popover_menu_new_from_model(model);
        g_object_unref(model);
        gtk_widget_set_parent(_popover, _view);
        var point = new GdkRectangle { X = x, Y = y, Width = 1, Height = 1 };
        gtk_popover_set_pointing_to(_popover, &point);
        gtk_popover_set_has_arrow(_popover, 0);
        gtk_popover_set_position(_popover, GtkPosBottom);
        if (Environment.GetEnvironmentVariable("SPIKE_HALIGN") == "start")
        {
            // GTK centres a popover on its point; a context menu starts at the pointer.
            gtk_widget_set_halign(_popover, 1);
        }

        g_signal_connect_data(_popover, "map", (nint)(delegate* unmanaged<nint, nint, void>)&OnMenuMapped, 0, 0, 0);
        g_signal_connect_data(_popover, "closed", (nint)(delegate* unmanaged<nint, nint, void>)&OnMenuClosed, 0, 0, 0);
        _chosen = null;
        gtk_popover_popup(_popover);
    }

    [UnmanagedCallersOnly]
    private static void OnMenuMapped(nint popover, nint data)
    {
        var mapped = Now;
        var surface = gtk_native_get_surface(popover);
        var xid = surface == 0 ? 0 : gdk_x11_surface_get_xid(surface);
        var x = 0;
        var y = 0;
        if (xid != 0)
        {
            XTranslateCoordinates(_display, xid, XDefaultRootWindow(_display), 0, 0, out x, out y, out _);
        }

        _menuShown.TrySetResult(new JsonObject { ["mappedMs"] = mapped - _contextAt, ["rootX"] = x, ["rootY"] = y });
    }

    [UnmanagedCallersOnly]
    private static unsafe void OnMenuClosed(nint popover, nint data)
    {
        _menuClosed.TrySetResult(Now);

        // Unparented later: GTK still uses the popover while "closed" runs.
        var closing = popover;
        g_idle_add(&Unparent, closing);
    }

    [UnmanagedCallersOnly]
    private static int Unparent(nint popover)
    {
        gtk_widget_unparent(popover);
        return 0;
    }

    private static async Task<JsonObject> MenuAsync(string label, Func<Task> answer, int pageX = 400, int pageY = 300)
    {
        _menuShown = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _menuClosed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var before = Now;
        var target = await RootPointAsync(pageX, pageY);
        await ClickAsync(target.X, target.Y, 3);
        var shown = await _menuShown.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(400);
        var gap = LoopGap(Now - 400);
        var ticks = PageTicks(Now - 400);
        await answer();
        var closed = await _menuClosed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(300);
        var contextEvent = Events.LastOrDefault(e => (string?)e["type"] == "contextmenu");
        var clicksAfter = Events.Count(e => (string?)e["type"] == "mousedown" && (double)e["at"]! > closed - 50 && (int?)e["button"] == 0);
        return new JsonObject
        {
            ["run"] = label,
            ["pagePoint"] = $"{contextEvent?["x"]},{contextEvent?["y"]}",
            ["rootPointRequested"] = $"{target.X},{target.Y}",
            ["menuRootTopLeft"] = $"{shown["rootX"]},{shown["rootY"]}",
            ["showMs"] = shown["mappedMs"]!.GetValue<double>(),
            ["clickToShowMs"] = _contextAt - before > 0 ? (double)shown["mappedMs"]! + (_contextAt - before) : null,
            ["chosen"] = _chosen,
            ["loopLargestGapWhileOpenMs"] = gap,
            ["pageTicksWhileOpen400ms"] = ticks,
            ["leftClicksReachingPageAfterClose"] = clicksAfter,
        };
    }

    // ---- The browser's dialogs ---------------------------------------------------------------------------------

    private static readonly string[] DialogTypes = ["alert", "confirm", "prompt", "before-unload"];

    [UnmanagedCallersOnly]
    private static int OnScriptDialog(nint view, nint dialog, nint data)
    {
        // Answered later: WebKit keeps the page's script waiting until webkit_script_dialog_close, while this loop runs.
        _pendingDialog = webkit_script_dialog_ref(dialog);
        var type = webkit_script_dialog_get_dialog_type(dialog);
        var message = Borrowed(webkit_script_dialog_get_message(dialog)) ?? "";
        Events.Enqueue(new JsonObject { ["type"] = "script-dialog", ["kind"] = DialogTypes[type], ["at"] = Now });
        if (type == 2)
        {
            ShowPrompt(message, Borrowed(webkit_script_dialog_prompt_get_default_text(dialog)) ?? "");
        }
        else
        {
            ShowAlert(message, confirm: type == 1);
        }

        _dialogShown.TrySetResult(Now);
        return 1;
    }

    private static unsafe void ShowAlert(string message, bool confirm)
    {
        var dialog = g_object_new_with_properties(gtk_alert_dialog_get_type(), 0, null, null);
        gtk_alert_dialog_set_message(dialog, message);
        var ok = Marshal.StringToCoTaskMemUTF8("OK");
        var cancel = Marshal.StringToCoTaskMemUTF8("Cancel");
        var labels = stackalloc nint[3];
        if (confirm)
        {
            labels[0] = cancel;
            labels[1] = ok;
            labels[2] = 0;
            gtk_alert_dialog_set_cancel_button(dialog, 0);
            gtk_alert_dialog_set_default_button(dialog, 1);
        }
        else
        {
            labels[0] = ok;
            labels[1] = 0;
            gtk_alert_dialog_set_cancel_button(dialog, 0);
            gtk_alert_dialog_set_default_button(dialog, 0);
        }

        gtk_alert_dialog_set_buttons(dialog, labels);
        Marshal.FreeCoTaskMem(ok);
        Marshal.FreeCoTaskMem(cancel);
        gtk_alert_dialog_set_modal(dialog, 1);
        gtk_alert_dialog_choose(dialog, _window, 0, &OnAlertChosen, confirm ? 1 : 0);
    }

    [UnmanagedCallersOnly]
    private static unsafe void OnAlertChosen(nint dialog, nint result, nint data)
    {
        nint error = 0;
        var button = gtk_alert_dialog_choose_finish(dialog, result, &error);
        if (error != 0)
        {
            g_error_free(error);
            button = -1;
        }

        g_object_unref(dialog);
        var confirm = data == 1;
        if (confirm)
        {
            webkit_script_dialog_confirm_set_confirmed(_pendingDialog, button == 1 ? 1 : 0);
        }

        Events.Enqueue(new JsonObject { ["type"] = "native-answer", ["button"] = button, ["at"] = Now });
        CloseDialog();
    }

    private static unsafe void ShowPrompt(string message, string defaultText)
    {
        _promptWindow = gtk_window_new();
        gtk_window_set_title(_promptWindow, "menus spike");
        gtk_window_set_transient_for(_promptWindow, _window);
        gtk_window_set_modal(_promptWindow, 1);
        gtk_window_set_default_size(_promptWindow, 360, -1);
        var box = gtk_box_new(1, 8);
        gtk_widget_set_margin_start(box, 16);
        gtk_widget_set_margin_end(box, 16);
        gtk_widget_set_margin_top(box, 16);
        gtk_widget_set_margin_bottom(box, 16);
        gtk_box_append(box, gtk_label_new(message));
        _promptEntry = gtk_entry_new();
        gtk_editable_set_text(_promptEntry, defaultText);
        g_signal_connect_data(_promptEntry, "activate", (nint)(delegate* unmanaged<nint, nint, void>)&OnPromptOk, 0, 0, 0);
        gtk_box_append(box, _promptEntry);
        var buttons = gtk_box_new(0, 8);
        var cancel = gtk_button_new_with_label("Cancel");
        var ok = gtk_button_new_with_label("OK");
        g_signal_connect_data(cancel, "clicked", (nint)(delegate* unmanaged<nint, nint, void>)&OnPromptCancel, 0, 0, 0);
        g_signal_connect_data(ok, "clicked", (nint)(delegate* unmanaged<nint, nint, void>)&OnPromptOk, 0, 0, 0);
        gtk_box_append(buttons, cancel);
        gtk_box_append(buttons, ok);
        gtk_box_append(box, buttons);
        gtk_window_set_child(_promptWindow, box);
        g_signal_connect_data(_promptWindow, "close-request", (nint)(delegate* unmanaged<nint, nint, int>)&OnPromptCloseRequest, 0, 0, 0);
        AddEscape(_promptWindow);
        gtk_window_present(_promptWindow);
        gtk_widget_grab_focus(_promptEntry);
    }

    [DllImport("libgtk-4.so.1")] private static extern nint gtk_event_controller_key_new();
    [DllImport("libgtk-4.so.1")] private static extern void gtk_widget_add_controller(nint widget, nint controller);

    private static unsafe void AddEscape(nint window)
    {
        var keys = gtk_event_controller_key_new();
        g_signal_connect_data(keys, "key-pressed", (nint)(delegate* unmanaged<nint, uint, uint, uint, nint, int>)&OnPromptKey, 0, 0, 0);
        gtk_widget_add_controller(window, keys);
    }

    [UnmanagedCallersOnly]
    private static int OnPromptKey(nint controller, uint keyval, uint keycode, uint state, nint data)
    {
        if (keyval != 0xff1b)
        {
            return 0;
        }

        FinishPrompt(null);
        return 1;
    }

    [UnmanagedCallersOnly]
    private static void OnPromptOk(nint widget, nint data) => FinishPrompt(Borrowed(gtk_editable_get_text(_promptEntry)) ?? "");

    [UnmanagedCallersOnly]
    private static void OnPromptCancel(nint widget, nint data) => FinishPrompt(null);

    [UnmanagedCallersOnly]
    private static int OnPromptCloseRequest(nint window, nint data)
    {
        FinishPrompt(null);
        return 1;
    }

    private static void FinishPrompt(string? text)
    {
        if (_promptWindow == 0)
        {
            return;
        }

        // A prompt left without setting its text answers null, as the browser's Cancel does.
        if (text is not null)
        {
            webkit_script_dialog_prompt_set_text(_pendingDialog, text);
        }

        Events.Enqueue(new JsonObject { ["type"] = "native-answer", ["text"] = text, ["at"] = Now });
        var window = _promptWindow;
        _promptWindow = 0;
        gtk_window_destroy(window);
        CloseDialog();
    }

    private static void CloseDialog()
    {
        var dialog = _pendingDialog;
        _pendingDialog = 0;
        webkit_script_dialog_close(dialog);
        webkit_script_dialog_unref(dialog);
    }

    private static async Task<JsonObject> DialogAsync(string kind, Func<Task> answer, string how = "return")
    {
        _dialogResult = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _dialogShown = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = Now;
        await OnLoop(() => webkit_web_view_evaluate_javascript(_view, $"runDialog('{kind}')", -1, 0, 0, 0, 0, 0));
        var shown = await _dialogShown.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(600);
        var gap = LoopGap(Now - 600);
        var ticks = PageTicks(Now - 600);
        await answer();
        JsonObject result;
        try
        {
            result = await _dialogResult.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (TimeoutException)
        {
            result = new JsonObject { ["value"] = "(no answer reached the page within 10 s)" };
        }

        return new JsonObject
        {
            ["kind"] = kind,
            ["answered"] = how,
            ["signalMs"] = shown - asked,
            ["pageValue"] = result["value"]?.DeepClone(),
            ["pageBlockedMs"] = result["blockedMs"]?.DeepClone(),
            ["loopLargestGapWhileOpenMs"] = gap,
            ["pageTicksWhileOpen600ms"] = ticks,
        };
    }

    // ---- Helpers -----------------------------------------------------------------------------------------------

    private static unsafe Task OnLoop(Action action)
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
        g_idle_add(&Pump, 0);
        return done.Task;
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
            var ticks = LoopTicks.Where(t => t >= since).ToList();
            var gaps = ticks.Zip(ticks.Skip(1), (a, b) => b - a).ToList();
            return gaps.Count == 0 ? -1 : Math.Round(gaps.Max(), 1);
        }
    }

    private static int PageTicks(double since) => Events.Count(e => (string?)e["type"] == "tick" && (double)e["at"]! >= since);

    private static async Task<(int X, int Y)> RootPointAsync(int x, int y)
    {
        ulong xid = 0;
        await OnLoop(() => xid = gdk_x11_surface_get_xid(gtk_native_get_surface(_window)));
        XTranslateCoordinates(_display, xid, XDefaultRootWindow(_display), x, y, out var rootX, out var rootY, out _);
        return (rootX, rootY);
    }

    private static async Task ClickAsync(int x, int y, uint button)
    {
        var display = XOpenDisplay(0);
        XTestFakeMotionEvent(display, -1, x, y, 0);
        XFlush(display);
        await Task.Delay(120);
        XTestFakeButtonEvent(display, button, 1, 0);
        XTestFakeButtonEvent(display, button, 0, 0);
        XFlush(display);
    }

    private static async Task KeysAsync(params ulong[] keysyms)
    {
        var display = XOpenDisplay(0);
        foreach (var keysym in keysyms)
        {
            var code = XKeysymToKeycode(display, keysym);
            XTestFakeKeyEvent(display, code, 1, 0);
            XTestFakeKeyEvent(display, code, 0, 0);
            XFlush(display);
            await Task.Delay(120);
        }
    }
}
