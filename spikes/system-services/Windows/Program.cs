// Spike (M3f): see ../RESULTS.md. Modes, each run by ../Driver.cs inside Windows Sandbox as the signed-in user:
//   print <out.json> <printed file>   window.print(), ShowPrintUI, Spar's own print dialog with Print, print to PDF
//   noprinter <out.json>              the same dialog and Print with no printer installed
//   taskbar <out.json> <png folder>   ITaskbarList3 progress and a drawn overlay badge, then Explorer restarted
//   power <out.json> <seconds>        what a hidden top-level and a message-only window hear (power, session, display)
//   awake <out.json> <seconds>        a power request with a reason, and SetThreadExecutionState from a thread that ends
//   network <out.json> <seconds>      the page, NetworkChange, NetworkInterface and the connectivity hint, side by side
//   host-network <out.json>           read-only, on the host: which interfaces keep the network "available"
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using static SystemSpike.Win32;

namespace SystemSpike;

internal static class Program
{
    public static readonly Stopwatch Clock = Stopwatch.StartNew();

    public static double Now => Math.Round(Clock.Elapsed.TotalMilliseconds, 1);

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            return args[0] switch
            {
                "print" => PageForm.Run(args, PageForm.Scenario.Print),
                "noprinter" => PageForm.Run(args, PageForm.Scenario.NoPrinter),
                "network" => PageForm.Run(args, PageForm.Scenario.Network),
                "taskbar" => TaskbarForm.Run(args),
                "power" => PowerProbe.Run(args),
                "awake" => PowerProbe.Awake(args),
                "host-network" => NetworkProbe.Host(args),
                _ => 2,
            };
        }
        catch (Exception error)
        {
            File.WriteAllText(args.Length > 1 ? args[1] + ".error.txt" : "error.txt", error.ToString());
            return 1;
        }
    }

    public static void Save(string path, JsonNode node) =>
        File.WriteAllText(path, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
}

/// <summary>Lists visible top-level windows of every process, to see which dialog appeared and whose it was.</summary>
internal static unsafe class WindowList
{
    private static List<nint>? _found;

    public static HashSet<nint> Visible()
    {
        _found = [];
        EnumWindows(&Collect, 0);
        return [.. _found];
    }

    public static JsonArray Describe(IEnumerable<nint> windows)
    {
        var array = new JsonArray();
        foreach (var window in windows)
        {
            uint process;
            GetWindowThreadProcessId(window, &process);
            string name;
            try
            {
                name = Process.GetProcessById((int)process).ProcessName;
            }
            catch (ArgumentException)
            {
                name = "?";
            }

            array.Add(new JsonObject { ["class"] = ClassName(window), ["title"] = Title(window), ["process"] = name, ["own"] = process == Environment.ProcessId });
        }

        return array;
    }

    [UnmanagedCallersOnly]
    private static int Collect(nint window, nint parameter)
    {
        if (IsWindowVisible(window) != 0)
        {
            _found!.Add(window);
        }

        return 1;
    }
}

/// <summary>A WebView2 window for the printing and network scenarios.</summary>
internal sealed class PageForm : Form
{
    public enum Scenario { Print, NoPrinter, Network }

    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly JsonObject _results = [];
    private readonly JsonArray _pageEvents = [];
    private readonly List<double> _ticks = [];
    private readonly string[] _args;
    private readonly Scenario _scenario;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private PageForm(string[] args, Scenario scenario)
    {
        _args = args;
        _scenario = scenario;
        Text = "system spike";
        ClientSize = new Size(900, 700);
        StartPosition = FormStartPosition.Manual;
        Location = new Point(80, 60);
        Controls.Add(_web);
        var timer = new System.Windows.Forms.Timer { Interval = 10 };
        timer.Tick += (_, _) =>
        {
            lock (_ticks)
            {
                _ticks.Add(Program.Now);
            }
        };
        timer.Start();
        Shown += async (_, _) => await StartAsync();
    }

    private CoreWebView2 Core => _web.CoreWebView2;

    public static int Run(string[] args, Scenario scenario)
    {
        Application.Run(new PageForm(args, scenario));
        return 0;
    }

    private async Task StartAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "system-spike-profile");
        var environment = await CoreWebView2Environment.CreateAsync(null, folder);
        await _web.EnsureCoreWebView2Async(environment);
        Core.Settings.AreDefaultContextMenusEnabled = false;
        Core.WebMessageReceived += OnMessage;
        Core.NavigateToString(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "page.html")));
        Activate();

        // A watchdog: a step that never returns (a dialog nobody closes, a spooler that hangs) still leaves the
        // results gathered so far.
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(150));
            try
            {
                var partial = (JsonObject)_results.DeepClone();
                partial["watchdog"] = "the probe was ended after 150 s";
                partial["openWindows"] = WindowList.Describe(WindowList.Visible());
                Program.Save(_args[1], partial);
            }
            finally
            {
                Environment.Exit(3);
            }
        });

        await _ready.Task;
        try
        {
            switch (_scenario)
            {
                case Scenario.Print:
                    await PrintAsync();
                    break;
                case Scenario.NoPrinter:
                    await NoPrinterAsync();
                    break;
                case Scenario.Network:
                    await NetworkAsync(int.Parse(_args[2]));
                    break;
            }
        }
        catch (Exception error)
        {
            _results["error"] = error.ToString();
        }

        _results["pageEvents"] = _pageEvents.DeepClone();
        Program.Save(_args[1], _results);
        Close();
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        var message = JsonNode.Parse(e.TryGetWebMessageAsString())!.AsObject();
        message["hostAt"] = Program.Now;
        _pageEvents.Add(message);
        if ((string?)message["type"] == "ready")
        {
            _ready.TrySetResult();
        }
    }

    // ---- Printing ---------------------------------------------------------------------------------------------

    private async Task PrintAsync()
    {
        var printed = _args[2];

        // 1. The page's own window.print(), as the engine handles it.
        _results["windowPrint"] = await StepAsync(async () =>
        {
            _ = Core.ExecuteScriptAsync("setTimeout(() => window.callPrint(), 0)");
            return new JsonObject();
        }, escapeAfter: 3000);

        // 2. WebView2's own dialogs: the browser's preview and the system's dialog.
        _results["showPrintUiBrowser"] = await StepAsync(() =>
        {
            Core.ShowPrintUI(CoreWebView2PrintDialogKind.Browser);
            return Task.FromResult(new JsonObject());
        }, escapeAfter: 3000);
        _results["showPrintUiSystem"] = await StepAsync(() =>
        {
            Core.ShowPrintUI(CoreWebView2PrintDialogKind.System);
            return Task.FromResult(new JsonObject());
        }, escapeAfter: 3000);

        // 3. Spar's own dialog on a thread of its own: dismissed, then accepted and printed with Print.
        _results["ownDialogEscape"] = await StepAsync(() => OwnDialogAsync(), escapeAfter: 2000);
        _results["ownDialogPrint"] = await StepAsync(async () =>
        {
            var chosen = await OwnDialogAsync();
            if ((uint?)chosen["action"] != 1)
            {
                return chosen;
            }

            var settings = Core.Environment.CreatePrintSettings();
            settings.PrinterName = (string)chosen["printer"]!;
            settings.Copies = (int)(uint)chosen["copies"]!;
            settings.Orientation = (int)chosen["orientation"]! == 2 ? CoreWebView2PrintOrientation.Landscape : CoreWebView2PrintOrientation.Portrait;
            var clock = Stopwatch.StartNew();
            var status = await Core.PrintAsync(settings);
            chosen["printStatus"] = status.ToString();
            chosen["printMs"] = clock.Elapsed.TotalMilliseconds;
            await Task.Delay(3000);
            chosen["printedFile"] = File.Exists(printed) ? new FileInfo(printed).Length : -1;
            if (File.Exists(printed))
            {
                File.Copy(printed, Path.ChangeExtension(_args[1], ".printed.pdf"), overwrite: true);
            }

            return chosen;
        }, returnAfter: 2000);

        // 4. Print with a printer that does not exist, and with none named (the default printer).
        _results["printUnknownPrinter"] = await StepAsync(async () =>
        {
            var settings = Core.Environment.CreatePrintSettings();
            settings.PrinterName = "No Such Printer";
            return new JsonObject { ["status"] = (await Core.PrintAsync(settings)).ToString() };
        });
        _results["printDefault"] = await StepAsync(async () =>
            new JsonObject { ["status"] = (await Core.PrintAsync(Core.Environment.CreatePrintSettings())).ToString() });

        // 5. Print to PDF with options.
        _results["pdf"] = await PdfAsync();

        // 6. window.print() replaced by a document-creation script, as Spar's injected script would.
        await Core.AddScriptToExecuteOnDocumentCreatedAsync(
            "window.print = () => chrome.webview.postMessage(JSON.stringify({ type: 'print-routed' }));");
        _ready.TrySetResult();
        var reloaded = new TaskCompletionSource();
        Core.NavigationCompleted += (_, _) => reloaded.TrySetResult();
        Core.Reload();
        await reloaded.Task;
        await Task.Delay(1000);
        _results["windowPrintRouted"] = await StepAsync(async () =>
        {
            _ = Core.ExecuteScriptAsync("window.callPrint()");
            await Task.Delay(500);
            return new JsonObject();
        });
    }

    private async Task NoPrinterAsync()
    {
        _results["ownDialog"] = await StepAsync(() => OwnDialogAsync(), escapeAfter: 2000);
        _results["printDefault"] = await StepAsync(async () =>
            new JsonObject { ["status"] = (await Core.PrintAsync(Core.Environment.CreatePrintSettings())).ToString() });
        _results["showPrintUiSystem"] = await StepAsync(() =>
        {
            Core.ShowPrintUI(CoreWebView2PrintDialogKind.System);
            return Task.FromResult(new JsonObject());
        }, escapeAfter: 3000);
        _results["pdf"] = await PdfAsync();
    }

    private async Task<JsonObject> PdfAsync()
    {
        var results = new JsonObject();
        var folder = Path.GetDirectoryName(_args[1])!;
        var cases = new (string Name, double Width, double Height, bool Landscape, double Margin, bool Background)[]
        {
            ("a4-portrait", 8.27, 11.69, false, 0.4, true),
            ("letter-landscape", 8.5, 11, true, 0.4, true),
            ("a4-no-margins-no-background", 8.27, 11.69, false, 0, false),
        };
        foreach (var (name, width, height, landscape, margin, background) in cases)
        {
            for (var run = 0; run < 3; run++)
            {
                var settings = Core.Environment.CreatePrintSettings();
                settings.PageWidth = width;
                settings.PageHeight = height;
                settings.Orientation = landscape ? CoreWebView2PrintOrientation.Landscape : CoreWebView2PrintOrientation.Portrait;
                settings.MarginTop = settings.MarginBottom = settings.MarginLeft = settings.MarginRight = margin;
                settings.ShouldPrintBackgrounds = background;
                settings.ShouldPrintHeaderAndFooter = false;
                var path = Path.Combine(folder, $"pdf-{name}.pdf");
                var gap = GapWatch.Start(_ticks);
                var clock = Stopwatch.StartNew();
                var ok = await Core.PrintToPdfAsync(path, settings);
                var ms = clock.Elapsed.TotalMilliseconds;
                results[$"{name}-{run}"] = new JsonObject
                {
                    ["ok"] = ok,
                    ["ms"] = ms,
                    ["bytes"] = File.Exists(path) ? new FileInfo(path).Length : -1,
                    ["mediaBox"] = MediaBox(path),
                    ["uiGapMs"] = gap.Stop(),
                };
            }
        }

        var streamClock = Stopwatch.StartNew();
        using var stream = await Core.PrintToPdfStreamAsync(Core.Environment.CreatePrintSettings());
        results["stream"] = new JsonObject { ["ms"] = streamClock.Elapsed.TotalMilliseconds, ["bytes"] = stream.Length };
        return results;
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

    /// <summary>The system's print dialog (PrintDlgEx) on an STA thread of its own, owned by the window.</summary>
    private Task<JsonObject> OwnDialogAsync()
    {
        var owner = Handle;
        var done = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => done.SetResult(ShowPrintDialog(owner)));
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static unsafe JsonObject ShowPrintDialog(nint owner)
    {
        var ranges = stackalloc PageRange[10];
        var dialog = new PrintDialogEx
        {
            StructSize = (uint)sizeof(PrintDialogEx),
            Owner = owner,
            Flags = 0x4 | 0x800000 | 0x40000, // no selection, no current page, copies in the DEVMODE
            MaxPageRanges = 10,
            PageRanges = ranges,
            MinPage = 1,
            MaxPage = 9999,
            StartPage = 0xFFFFFFFF,
        };
        var clock = Stopwatch.StartNew();
        var hr = PrintDlgExW(&dialog);
        var result = new JsonObject
        {
            ["hr"] = $"0x{hr:X8}",
            ["action"] = dialog.ResultAction,
            ["extendedError"] = $"0x{CommDlgExtendedError():X}",
            ["ms"] = clock.Elapsed.TotalMilliseconds,
            ["pageRanges"] = dialog.PageRangeCount,
        };
        if (dialog.DevNames != 0)
        {
            var names = (ushort*)GlobalLock(dialog.DevNames);
            result["printer"] = new string((char*)names + names[1]);
            GlobalUnlock(dialog.DevNames);
            GlobalFree(dialog.DevNames);
        }

        if (dialog.DevMode != 0)
        {
            var mode = (byte*)GlobalLock(dialog.DevMode);
            result["orientation"] = *(short*)(mode + 76);
            result["paper"] = *(short*)(mode + 78);
            result["copies"] = (uint)*(short*)(mode + 86);
            result["color"] = *(short*)(mode + 92);
            result["duplex"] = *(short*)(mode + 94);
            GlobalUnlock(dialog.DevMode);
            GlobalFree(dialog.DevMode);
        }

        return result;
    }

    /// <summary>
    /// Runs one step and records the windows that appeared, the page's events, the UI thread's largest gap, and the
    /// page's ticks; presses Escape or Return in the foreground window after a delay, as a user would.
    /// </summary>
    private async Task<JsonObject> StepAsync(Func<Task<JsonObject>> step, int escapeAfter = 0, int returnAfter = 0)
    {
        var before = WindowList.Visible();
        var eventsBefore = _pageEvents.Count;
        var gap = GapWatch.Start(_ticks);
        var clock = Stopwatch.StartNew();
        JsonArray? appeared = null;
        if (escapeAfter > 0 || returnAfter > 0)
        {
            var delay = Math.Max(escapeAfter, returnAfter);
            var key = (byte)(escapeAfter > 0 ? 0x1B : 0x0D);
            _ = Task.Run(async () =>
            {
                await Task.Delay(delay);
                var now = WindowList.Visible();
                appeared = WindowList.Describe(now.Except(before));
                Press(key);
            });
        }

        JsonObject result;
        try
        {
            result = await step().WaitAsync(TimeSpan.FromSeconds(25));
        }
        catch (TimeoutException)
        {
            result = new JsonObject { ["timedOut"] = "no answer within 25 s", ["openWindows"] = WindowList.Describe(WindowList.Visible()) };
            Press(0x1B);
        }

        result["callMs"] = clock.Elapsed.TotalMilliseconds;
        await Task.Delay(Math.Max(escapeAfter, returnAfter) + 1500);
        result["uiGapMs"] = gap.Stop();
        result["appeared"] = appeared?.DeepClone() ?? WindowList.Describe(WindowList.Visible().Except(before));
        result["pageEvents"] = new JsonArray([.. _pageEvents.Skip(eventsBefore).Select(e => e!.DeepClone())]);
        return result;
    }

    // ---- Network ----------------------------------------------------------------------------------------------

    private async Task NetworkAsync(int seconds)
    {
        var probe = new NetworkProbe();
        probe.Start();
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        _results["host"] = probe.Stop();
    }
}

/// <summary>The UI thread's largest gap between its 10 ms timer's ticks over a step.</summary>
internal sealed class GapWatch
{
    private readonly List<double> _ticks;
    private readonly double _from;

    private GapWatch(List<double> ticks)
    {
        _ticks = ticks;
        _from = Program.Now;
    }

    public static GapWatch Start(List<double> ticks) => new(ticks);

    public double Stop()
    {
        var to = Program.Now;
        lock (_ticks)
        {
            var inside = _ticks.Where(t => t >= _from && t <= to).Prepend(_from).Append(to).ToArray();
            var largest = 0.0;
            for (var i = 1; i < inside.Length; i++)
            {
                largest = Math.Max(largest, inside[i] - inside[i - 1]);
            }

            return Math.Round(largest, 1);
        }
    }
}

/// <summary>NetworkChange, NetworkInterface and the connectivity hint, logged on every change.</summary>
internal sealed class NetworkProbe
{
    private static NetworkProbe? _current;
    private readonly JsonArray _events = [];
    private readonly CancellationTokenSource _stop = new();
    private nint _notification;

    public unsafe void Start()
    {
        _current = this;
        Add("start", Snapshot());
        NetworkChange.NetworkAvailabilityChanged += (_, e) => Add("NetworkAvailabilityChanged", new JsonObject { ["available"] = e.IsAvailable });
        NetworkChange.NetworkAddressChanged += (_, _) => Add("NetworkAddressChanged", new JsonObject { ["getIsNetworkAvailable"] = NetworkInterface.GetIsNetworkAvailable() });
        nint handle;
        var hr = NotifyNetworkConnectivityHintChange(&OnHint, 0, 0, &handle);
        _notification = handle;
        Add("notifyHintRegistered", new JsonObject { ["result"] = hr });
        _ = Task.Run(PollAsync);
    }

    private async Task PollAsync()
    {
        var last = "";
        while (!_stop.IsCancellationRequested)
        {
            var now = Snapshot();
            var text = now.ToJsonString();
            if (text != last)
            {
                Add("poll", now);
                last = text;
            }

            await Task.Delay(250);
        }
    }

    public JsonObject Stop()
    {
        _stop.Cancel();
        CancelMibChangeNotify2(_notification);
        return new JsonObject { ["events"] = _events.DeepClone(), ["interfaces"] = Interfaces() };
    }

    public static int Host(string[] args)
    {
        Program.Save(args[1], new JsonObject { ["now"] = Snapshot(), ["interfaces"] = Interfaces() });
        return 0;
    }

    private static unsafe JsonObject Snapshot()
    {
        ConnectivityHint hint;
        var hr = GetNetworkConnectivityHint(&hint);
        return new JsonObject
        {
            ["getIsNetworkAvailable"] = NetworkInterface.GetIsNetworkAvailable(),
            ["hintResult"] = hr,
            ["hintLevel"] = hint.Level,
            ["hintCost"] = hint.Cost,
        };
    }

    private static JsonArray Interfaces()
    {
        var array = new JsonArray();
        foreach (var item in NetworkInterface.GetAllNetworkInterfaces())
        {
            array.Add(new JsonObject
            {
                ["description"] = item.Description,
                ["type"] = item.NetworkInterfaceType.ToString(),
                ["status"] = item.OperationalStatus.ToString(),
                ["hasGateway"] = item.GetIPProperties().GatewayAddresses.Count > 0,
            });
        }

        return array;
    }

    private void Add(string type, JsonObject data)
    {
        data["type"] = type;
        data["at"] = Program.Now;
        lock (_events)
        {
            _events.Add(data);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnHint(nint context, ConnectivityHint hint) =>
        _current?.Add("hintChanged", new JsonObject { ["level"] = hint.Level, ["cost"] = hint.Cost });
}

/// <summary>Progress and an overlay badge on the window's taskbar button, and what an Explorer restart does to them.</summary>
internal sealed class TaskbarForm : Form
{
    private static readonly uint ButtonCreated = RegisterWindowMessageW("TaskbarButtonCreated");
    private readonly JsonObject _results = [];
    private readonly JsonArray _buttonCreated = [];
    private readonly string[] _args;
    private readonly double _created;
    private ITaskbarList3? _taskbar;
    private TaskCompletionSource _button = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private TaskbarForm(string[] args)
    {
        _args = args;
        Text = "Copy job";
        ClientSize = new Size(600, 300);
        StartPosition = FormStartPosition.Manual;
        Location = new Point(200, 200);
        _created = Program.Now;
        Shown += async (_, _) => await RunAsync();
    }

    public static int Run(string[] args)
    {
        Application.Run(new TaskbarForm(args));
        return 0;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == ButtonCreated)
        {
            _buttonCreated.Add(Program.Now - _created);
            _button.TrySetResult();
        }

        base.WndProc(ref m);
    }

    private async Task RunAsync()
    {
        var folder = _args[2];
        Directory.CreateDirectory(folder);
        _taskbar = (ITaskbarList3)new TaskbarList();
        _results["hrInit"] = _taskbar.HrInit();

        // A tool window, as Spar's test windows are: does it get a button at all?
        using (var tool = new ToolForm())
        {
            tool.Show();
            await Task.Delay(1500);
            _results["toolWindowButtonCreated"] = tool.ButtonCreated;
            _results["toolWindowSetProgress"] = $"0x{_taskbar.SetProgressValue(tool.Handle, 50, 100):X8}";
        }

        var waited = await Task.WhenAny(_button.Task, Task.Delay(5000)) == _button.Task;
        _results["buttonCreatedSeen"] = waited;
        await Task.Delay(500);

        var steps = new JsonArray();
        async Task Shot(string name, Func<int> action)
        {
            var hr = action();
            await Task.Delay(700);
            steps.Add(new JsonObject { ["step"] = name, ["hr"] = $"0x{hr:X8}" });
            CaptureTaskbar(Path.Combine(folder, $"taskbar-{steps.Count:00}-{name}.png"));
        }

        await Shot("none", () => 0);
        await Shot("normal-30", () => _taskbar.SetProgressState(Handle, 2) | _taskbar.SetProgressValue(Handle, 30, 100));
        await Shot("normal-70", () => _taskbar.SetProgressValue(Handle, 70, 100));
        await Shot("indeterminate", () => _taskbar.SetProgressState(Handle, 1));
        await Shot("paused-60", () => _taskbar.SetProgressState(Handle, 8) | _taskbar.SetProgressValue(Handle, 60, 100));
        await Shot("error-60", () => _taskbar.SetProgressState(Handle, 4) | _taskbar.SetProgressValue(Handle, 60, 100));
        await Shot("badge-3", () => Badge("3", "3 tables with warnings"));
        await Shot("badge-99plus", () => Badge("99+", "More than 99 tables with warnings"));
        await Shot("badge-cleared", () => _taskbar.SetOverlayIcon(Handle, 0, null));
        await Shot("progress-cleared", () => _taskbar.SetProgressState(Handle, 0));

        // The badge drawn at the sizes the taskbar asks for at 100, 125, 150 and 200 % (SM_CXSMICON scales with DPI).
        foreach (var size in new[] { 16, 20, 24, 32 })
        {
            using var bitmap = DrawBadge("3", size);
            bitmap.Save(Path.Combine(folder, $"badge-3-{size}px.png"), ImageFormat.Png);
            using var wide = DrawBadge("99+", size);
            wide.Save(Path.Combine(folder, $"badge-99plus-{size}px.png"), ImageFormat.Png);
        }

        // Explorer restarted while progress and a badge are shown.
        await Shot("before-restart", () => _taskbar.SetProgressState(Handle, 2) | _taskbar.SetProgressValue(Handle, 40, 100) | Badge("3", "3"));
        _button = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var restarted = Program.Now;
        foreach (var explorer in Process.GetProcessesByName("explorer"))
        {
            explorer.Kill();
        }

        Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
        var again = await Task.WhenAny(_button.Task, Task.Delay(20000)) == _button.Task;
        _results["afterRestartButtonCreated"] = again;
        _results["afterRestartMs"] = Program.Now - restarted;
        await Task.Delay(3000);
        await Shot("after-restart-as-is", () => 0);
        await Shot("after-restart-set-again", () => _taskbar.SetProgressState(Handle, 2) | _taskbar.SetProgressValue(Handle, 40, 100) | Badge("3", "3"));

        _results["steps"] = steps;
        _results["buttonCreatedAtMs"] = _buttonCreated.DeepClone();
        _results["dpi"] = DeviceDpi;
        Program.Save(_args[1], _results);
        Close();
    }

    private int Badge(string text, string description)
    {
        var size = SystemInformation.SmallIconSize.Width * DeviceDpi / 96;
        using var bitmap = DrawBadge(text, size);
        var icon = bitmap.GetHicon();
        var hr = _taskbar!.SetOverlayIcon(Handle, icon, description);
        DestroyIcon(icon);
        return hr;
    }

    private static Bitmap DrawBadge(string text, int size)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        graphics.Clear(Color.Transparent);
        using var fill = new SolidBrush(Color.FromArgb(0xC4, 0x2B, 0x1C));
        graphics.FillEllipse(fill, 0, 0, size - 1, size - 1);
        var fontSize = size * (text.Length > 2 ? 0.36f : text.Length > 1 ? 0.48f : 0.62f);
        using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        graphics.DrawString(text, font, Brushes.White, new RectangleF(0, 0, size, size), format);
        return bitmap;
    }

    private static unsafe void CaptureTaskbar(string path)
    {
        var tray = FindWindowW("Shell_TrayWnd", null);
        Rect rect;
        GetWindowRect(tray, &rect);
        var width = Math.Max(1, rect.Right - rect.Left);
        var height = Math.Max(1, rect.Bottom - rect.Top);
        using var bitmap = new Bitmap(width, height);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(rect.Left, rect.Top, 0, 0, new Size(width, height));
        }

        bitmap.Save(path, ImageFormat.Png);
    }

    private sealed class ToolForm : Form
    {
        public bool ButtonCreated { get; private set; }

        public ToolForm()
        {
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-32000, -32000);
            ShowInTaskbar = false;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                parameters.ExStyle |= 0x80 | 0x08000000; // WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
                return parameters;
            }
        }

        protected override bool ShowWithoutActivation => true;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == TaskbarForm.ButtonCreated)
            {
                ButtonCreated = true;
            }

            base.WndProc(ref m);
        }
    }
}

/// <summary>Power, session and display messages to a hidden top-level window and a message-only one.</summary>
internal static unsafe class PowerProbe
{
    private static readonly JsonArray Events = [];

    public static int Run(string[] args)
    {
        var results = new JsonObject();
        var hidden = new ListeningWindow("hidden", messageOnly: false);
        var messageOnly = new ListeningWindow("message-only", messageOnly: true);
        foreach (var window in new[] { hidden, messageOnly })
        {
            var setting = ConsoleDisplayState;
            results[window.Name] = new JsonObject
            {
                ["suspendResume"] = RegisterSuspendResumeNotification(window.Handle, 0) != 0,
                ["displayState"] = RegisterPowerSettingNotification(window.Handle, &setting, 0) != 0,
                ["session"] = WTSRegisterSessionNotification(window.Handle, 0) != 0,
            };
        }

        var timer = new System.Windows.Forms.Timer { Interval = int.Parse(args[2]) * 1000 };
        timer.Tick += (_, _) => Application.ExitThread();
        timer.Start();
        Application.Run();
        results["events"] = Events.DeepClone();
        Program.Save(args[1], results);
        return 0;
    }

    public static int Awake(string[] args)
    {
        var results = new JsonObject();
        var reason = Marshal.StringToHGlobalUni("Copying tables (system spike)");
        var context = new ReasonContext { Version = 0, Flags = 1, SimpleReasonString = reason };
        var request = PowerCreateRequest(&context);
        results["created"] = request != -1;
        results["set"] = PowerSetRequest(request, 1) != 0; // PowerRequestSystemRequired

        var thread = new Thread(() => results["threadState"] = $"0x{SetThreadExecutionState(0x80000000 | 0x1):X}");
        thread.Start();
        thread.Join();
        results["threadEnded"] = Program.Now;

        File.WriteAllText(args[1] + ".set", "set");
        Thread.Sleep(int.Parse(args[2]) * 1000);
        results["cleared"] = PowerClearRequest(request, 1) != 0;
        File.WriteAllText(args[1] + ".cleared", "cleared");
        Thread.Sleep(int.Parse(args[2]) * 1000);
        Program.Save(args[1], results);
        return 0;
    }

    private sealed class ListeningWindow : NativeWindow
    {
        public ListeningWindow(string name, bool messageOnly)
        {
            Name = name;
            var parameters = new CreateParams { Caption = "system spike " + name };
            if (messageOnly)
            {
                parameters.Parent = -3; // HWND_MESSAGE
            }

            CreateHandle(parameters);
        }

        public string Name { get; }

        protected override void WndProc(ref Message m)
        {
            var message = (uint)m.Msg;
            if (message is WmPowerBroadcast or WmWtsSessionChange or WmQueryEndSession or WmEndSession)
            {
                var entry = new JsonObject
                {
                    ["window"] = Name,
                    ["at"] = Program.Now,
                    ["message"] = $"0x{message:X4}",
                    ["wParam"] = (long)m.WParam,
                };
                if (message == WmPowerBroadcast && m.WParam == 0x8013) // PBT_POWERSETTINGCHANGE
                {
                    var setting = (PowerBroadcastSetting*)m.LParam;
                    entry["setting"] = setting->Setting.ToString();
                    entry["value"] = setting->Data;
                }

                lock (Events)
                {
                    Events.Add(entry);
                }

                if (message == WmPowerBroadcast)
                {
                    m.Result = 1;
                    return;
                }
            }

            base.WndProc(ref m);
        }
    }
}
