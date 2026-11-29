// Spike (M3e): see ../RESULTS.md. Modes (each run by Driver.cs inside Windows Sandbox, as the signed-in user):
//   menus <out.json>                                      the popup menu and the browser's dialogs in a WebView2 window
//   tray <out> <uid|guid> <guid|-> <kill|clean|interact> <tip> [hidden|message]
//   rect <out> <hwnd> <uid> | rect <out> guid <guid>      whether Explorer still has an icon
//   delete <out> <hwnd> <uid> | delete <out> guid <guid>  removing another process's icon
//   registry <out> | registry-delete <out> <path part> | promote <out> <path part> | explorer <out>
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using static MenusSpike.Win32;

namespace MenusSpike;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            return args[0] switch
            {
                "menus" => MenusForm.Run(args[1]),
                "tray" => Tray.Run(args),
                "rect" => Tray.Rect(args),
                "delete" => Tray.DeleteOther(args),
                "registry" => Tray.DumpRegistry(args),
                "registry-delete" => Tray.DeleteRegistry(args),
                "promote" => Tray.Promote(args),
                "explorer" => Tray.RestartExplorer(args),
                _ => 2,
            };
        }
        catch (Exception error)
        {
            File.WriteAllText(args.Length > 1 ? args[1] : "error.txt", error.ToString());
            return 1;
        }
    }
}

/// <summary>
/// A WebView2 window: the page's right click gives the host a point, where a native popup menu opens
/// (<c>TrackPopupMenuEx</c>), and the page's alert, confirm and prompt are answered later through
/// <c>ScriptDialogOpening</c>'s deferral by a message box or an input box on a thread of their own. Real input
/// (<c>SendInput</c>) answers each. A 10 ms timer on the UI thread and the page's own 20 ms ticks show what keeps running.
/// </summary>
internal sealed class MenusForm : Form
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly JsonObject _results = [];
    private readonly List<(string Type, double At, JsonObject Message)> _events = [];
    private readonly List<double> _timerTicks = [];
    private readonly string _output;
    private readonly TaskCompletionSource _ready = new();
    private TaskCompletionSource<JsonObject> _menuDone = new();
    private TaskCompletionSource<JsonObject> _dialogResult = new();
    private TaskCompletionSource<double> _dialogShown = new();
    private double _contextAt;
    private static double _menuStartAt;
    private static nint _menuWindow;

    private static double Now => Clock.Elapsed.TotalMilliseconds;

    private MenusForm(string output)
    {
        _output = output;
        Text = "menus spike";
        ClientSize = new Size(900, 700);
        StartPosition = FormStartPosition.Manual;
        Location = new System.Drawing.Point(80, 60);
        Controls.Add(_web);
        var timer = new System.Windows.Forms.Timer { Interval = 10 };
        timer.Tick += (_, _) =>
        {
            lock (_timerTicks)
            {
                _timerTicks.Add(Now);
            }
        };
        timer.Start();
        Shown += async (_, _) => await StartAsync();
    }

    public static int Run(string output)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.Run(new MenusForm(output));
        return 0;
    }

    private async Task StartAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "menus-spike-profile");
        var environment = await CoreWebView2Environment.CreateAsync(null, folder);
        await _web.EnsureCoreWebView2Async(environment);
        var core = _web.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDefaultScriptDialogsEnabled = false;
        core.WebMessageReceived += OnMessage;
        core.ScriptDialogOpening += OnScriptDialog;
        core.NavigateToString(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "page.html")));
        Activate();
        _ = Task.Run(DriveAsync);
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        var message = JsonNode.Parse(e.TryGetWebMessageAsString())!.AsObject();
        var type = (string?)message["type"] ?? "";
        lock (_events)
        {
            _events.Add((type, Now, message));
        }

        switch (type)
        {
            case "frame":
                _ready.TrySetResult();
                break;
            case "contextmenu":
                // As menus.show would: the page's point reaches the host, which opens the menu once this handler has
                // returned (a nested loop inside a WebView2 event handler is avoided).
                _contextAt = Now;
                var x = (double)message["x"]!;
                var y = (double)message["y"]!;
                BeginInvoke(() => ShowMenu(x, y));
                break;
            case "dialog-result":
                _dialogResult.TrySetResult(message);
                break;
        }
    }

    // ---- The popup menu ----------------------------------------------------------------------------------------

    private unsafe void ShowMenu(double cssX, double cssY)
    {
        // CSS pixels of the page to the screen: the view's client origin plus the point at the window's DPI.
        var scale = DeviceDpi / 96.0;
        var origin = new Point();
        ClientToScreen(_web.Handle, &origin);
        var screenX = origin.X + (int)Math.Round(cssX * scale);
        var screenY = origin.Y + (int)Math.Round(cssY * scale);

        var menu = CreatePopupMenu();
        AppendMenuW(menu, MfString, 1, "Copy row");
        AppendMenuW(menu, MfString | MfGrayed, 2, "Disabled item");
        AppendMenuW(menu, MfString, 3, "Find table…");
        AppendMenuW(menu, MfSeparator, 0, null);
        AppendMenuW(menu, MfString | MfChecked, 4, "Refresh");
        var sub = CreatePopupMenu();
        AppendMenuW(sub, MfString, 5, "More item");
        AppendMenuW(menu, MfPopup, sub, "More");

        _menuStartAt = 0;
        _menuWindow = 0;
        var hook = SetWinEventHook(EventSystemMenuPopupStart, EventSystemMenuPopupStart, 0, &OnMenuEvent, (uint)Environment.ProcessId, 0, 0);
        var foregroundBefore = GetForegroundWindow() == Handle ? "this window" : ForegroundTitle();
        _initMenuAt = 0;
        var polled = 0.0;
        var polling = true;
        var poller = new Thread(() =>
        {
            // Independent of the UI thread: the first moment a menu window (class #32768) is visible.
            while (Volatile.Read(ref polling))
            {
                var menuWindow = FindWindowW("#32768", null);
                if (menuWindow != 0 && IsWindowVisible(menuWindow))
                {
                    polled = Now;
                    return;
                }

                Thread.Sleep(1);
            }
        }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
        poller.Start();
        var focusFirst = _focusFirst;
        if (focusFirst)
        {
            // The focus on this window, not the browser's child window of another process, before the menu takes it.
            SetFocus(Handle);
        }

        var called = Now;
        var chosen = TrackPopupMenuEx(menu, TpmReturnCmd | TpmRightButton, screenX, screenY, Handle, 0);
        var closed = Now;
        Volatile.Write(ref polling, false);
        poller.Join(100);
        UnhookWinEvent(hook);
        DestroyMenu(menu);
        Rect rect = default;
        _menuDone.TrySetResult(new JsonObject
        {
            ["pagePoint"] = $"{cssX},{cssY}",
            ["screenPoint"] = $"{screenX},{screenY}",
            ["dpi"] = DeviceDpi,
            ["showMs"] = _menuStartAt > 0 ? _menuStartAt - _contextAt : null,
            ["callToShowMs"] = _menuStartAt > 0 ? _menuStartAt - called : null,
            ["menuRect"] = MenuRect(),
            ["chosen"] = chosen,
            ["openMs"] = closed - called,
            ["closedAt"] = closed,
            ["callToInitMenuMs"] = _initMenuAt > 0 ? _initMenuAt - called : null,
            ["callToVisibleMs"] = polled > 0 ? polled - called : null,
            ["focusFirst"] = focusFirst,
            ["foregroundBefore"] = foregroundBefore,
        });
        _ = rect;
    }

    private double _initMenuAt;
    private bool _focusFirst;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0117 && _initMenuAt == 0)
        {
            _initMenuAt = Now; // WM_INITMENUPOPUP: the menu is about to show
        }

        base.WndProc(ref m);
    }

    private static string? _lastMenuRect;

    private static string? MenuRect() => _lastMenuRect;

    [UnmanagedCallersOnly]
    private static unsafe void OnMenuEvent(nint hook, uint eventType, nint window, int objectId, int childId, uint thread, uint time)
    {
        if (_menuStartAt == 0)
        {
            _menuStartAt = Now;
            _menuWindow = window;
            Rect rect;
            GetWindowRect(window, &rect);
            _lastMenuRect = rect.ToString();
        }
    }

    private async Task<JsonObject> MenuAsync(string label, Action answer, int pageX = 400, int pageY = 300)
    {
        _menuDone = new();
        var point = await ScreenPointAsync(pageX, pageY);
        var before = Now;
        ClickAt(point.X, point.Y, right: true);
        await Task.Delay(500);
        var gap = TimerGap(Now - 400);
        var ticks = PageTicks(Now - 400);
        answer();
        JsonObject done;
        try
        {
            done = await _menuDone.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (TimeoutException)
        {
            // What was seen, for the record: the page's right click, the menu's start, the foreground, the screen.
            int contextMenus;
            lock (_events)
            {
                contextMenus = _events.Count(e => e.Type == "contextmenu" && e.At > before);
            }

            var shot = Path.ChangeExtension(_output, $".{label}.png");
            using (var bitmap = new Bitmap(Screen.PrimaryScreen!.Bounds.Width, Screen.PrimaryScreen.Bounds.Height))
            {
                using (var graphics = Graphics.FromImage(bitmap))
                {
                    graphics.CopyFromScreen(0, 0, 0, 0, bitmap.Size);
                }

                bitmap.Save(shot);
            }

            // Escape, in case a menu is still open, so the run can go on.
            PressKeys(0x1B, 0x1B);
            return new JsonObject
            {
                ["run"] = label,
                ["timedOut"] = true,
                ["contextMenusSeen"] = contextMenus,
                ["menuStarted"] = _menuStartAt > 0,
                ["clickedAt"] = $"{point.X},{point.Y}",
                ["foreground"] = ForegroundTitle(),
                ["screenshot"] = Path.GetFileName(shot),
            };
        }
        await Task.Delay(300);
        int clicksAfter;
        lock (_events)
        {
            clicksAfter = _events.Count(e => e.Type == "mousedown" && e.At > (double)done["closedAt"]! - 50 && (int?)e.Message["button"] == 0);
        }

        done["run"] = label;
        done["clickToShowMs"] = done["showMs"] is null ? null : (double)done["showMs"]! + (_contextAt - before);
        done["uiTimerLargestGapWhileOpenMs"] = gap;
        done["pageTicksWhileOpen400ms"] = ticks;
        done["leftClicksReachingPageAfterClose"] = clicksAfter;
        return done;
    }

    private async Task<System.Drawing.Point> ScreenPointAsync(int x, int y)
    {
        var result = System.Drawing.Point.Empty;
        await InvokeAsync(() => result = ScreenPointNow(x, y));
        return result;
    }

    private unsafe System.Drawing.Point ScreenPointNow(int x, int y)
    {
        var scale = DeviceDpi / 96.0;
        var origin = new Point();
        ClientToScreen(_web.Handle, &origin);
        return new System.Drawing.Point(origin.X + (int)(x * scale), origin.Y + (int)(y * scale));
    }

    // ---- The browser's dialogs ---------------------------------------------------------------------------------

    private void OnScriptDialog(object? sender, CoreWebView2ScriptDialogOpeningEventArgs e)
    {
        // Answered later: the deferral keeps the page's script waiting while this thread goes on.
        var deferral = e.GetDeferral();
        var kind = e.Kind;
        var message = e.Message;
        var defaultText = e.DefaultText;
        var owner = Handle;
        lock (_events)
        {
            _events.Add(("script-dialog", Now, new JsonObject { ["kind"] = kind.ToString() }));
        }

        _dialogShown.TrySetResult(Now);
        var thread = new Thread(() =>
        {
            string? text = null;
            var accepted = false;
            if (kind == CoreWebView2ScriptDialogKind.Prompt)
            {
                text = InputBox.Show(owner, message, defaultText);
                accepted = text is not null;
            }
            else
            {
                var buttons = kind == CoreWebView2ScriptDialogKind.Confirm ? 1u : 0u; // MB_OKCANCEL, MB_OK
                var answer = MessageBoxW(owner, message, "menus spike", buttons);
                accepted = answer == 1;
            }

            BeginInvoke(() =>
            {
                if (accepted)
                {
                    if (text is not null)
                    {
                        e.ResultText = text;
                    }

                    e.Accept();
                }

                deferral.Complete();
            });
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
    }

    private async Task<JsonObject> DialogAsync(string kind, Action answer, string how)
    {
        _dialogResult = new();
        _dialogShown = new();
        var asked = Now;
        await InvokeAsync(() => _web.CoreWebView2.ExecuteScriptAsync($"runDialog('{kind}')"));
        var shown = await _dialogShown.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(700);
        var gap = TimerGap(Now - 600);
        var ticks = PageTicks(Now - 600);
        answer();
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
            ["uiTimerLargestGapWhileOpenMs"] = gap,
            ["pageTicksWhileOpen600ms"] = ticks,
            ["foregroundIsOwnersThread"] = ForegroundTitle(),
        };
    }

    private static string ForegroundTitle()
    {
        var window = GetForegroundWindow();
        var buffer = new char[128];
        var length = GetWindowTextW(window, buffer, buffer.Length);
        return new string(buffer, 0, length);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(nint window, char[] text, int max);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern int SystemParametersInfoW(uint action, uint parameter, out int value, uint winIni);

    /// <summary>SPI_GETMENUANIMATION and SPI_GETMENUFADE: whether menus animate, and whether by fading.</summary>
    private static string MenuAnimation()
    {
        SystemParametersInfoW(0x1002, 0, out var animation, 0);
        SystemParametersInfoW(0x1012, 0, out var fade, 0);
        return $"animation {animation}, fade {fade}";
    }

    // ---- The run ---------------------------------------------------------------------------------------------

    private async Task DriveAsync()
    {
        try
        {
            await _ready.Task.WaitAsync(TimeSpan.FromSeconds(60));
            await Task.Delay(1000);
            var menus = new JsonArray();
            _results["menus"] = menus;
            _results["menuAnimation"] = MenuAnimation();
            menus.Add(await MenuAsync("down-return", () => PressKeys(0x28, 0x0D)));
            menus.Add(await MenuAsync("down-down-return", () => PressKeys(0x28, 0x28, 0x0D)));
            menus.Add(await MenuAsync("down3-return", () => PressKeys(0x28, 0x28, 0x28, 0x0D)));
            for (var run = 0; run < 20; run++)
            {
                // The time to show, closed with Escape; every other run moves the focus to this window first.
                _focusFirst = run % 2 == 1;
                var menu = await MenuAsync($"timing-{run}", () => PressKeys(0x1B));
                menus.Add(menu);
                if (menu["timedOut"] is not null && run > 0)
                {
                    break;
                }
            }

            menus.Add(await MenuAsync("escape", () => PressKeys(0x1B)));
            menus.Add(await MenuAsync("click-outside", () =>
            {
                var outside = ScreenPointAsync(150, 600).GetAwaiter().GetResult();
                ClickAt(outside.X, outside.Y, right: false);
            }));
            menus.Add(await MenuAsync("near-corner", () => PressKeys(0x1B), 860, 660));

            var dialogs = new JsonArray();
            _results["dialogs"] = dialogs;
            dialogs.Add(await DialogAsync("alert", () => PressKeys(0x0D), "return"));
            dialogs.Add(await DialogAsync("confirm", () => PressKeys(0x0D), "return"));
            dialogs.Add(await DialogAsync("confirm", () => PressKeys(0x1B), "escape"));
            dialogs.Add(await DialogAsync("prompt", () => { PressKeys(0x41, 0x42, 0x43); PressKeys(0x0D); }, "typed abc"));
            dialogs.Add(await DialogAsync("prompt", () => PressKeys(0x1B), "escape"));
        }
        catch (Exception error)
        {
            _results["error"] = error.ToString();
        }

        File.WriteAllText(_output, _results.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        BeginInvoke(Close);
    }

    private double TimerGap(double since)
    {
        lock (_timerTicks)
        {
            var ticks = _timerTicks.Where(t => t >= since).ToList();
            var gaps = ticks.Zip(ticks.Skip(1), (a, b) => b - a).ToList();
            return gaps.Count == 0 ? -1 : Math.Round(gaps.Max(), 1);
        }
    }

    private int PageTicks(double since)
    {
        lock (_events)
        {
            return _events.Count(e => e.Type == "tick" && e.At >= since);
        }
    }
}
