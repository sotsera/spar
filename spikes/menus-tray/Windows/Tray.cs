using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using static MenusSpike.Win32;

namespace MenusSpike;

/// <summary>
/// The notification-area icon. Each mode is one process, so a run can end as an app is ended: cleanly (the icon
/// deleted), or killed (nothing deleted), and a later process can look for or remove what it left.
/// </summary>
internal static unsafe class Tray
{
    private const uint CallbackMessage = WmApp + 1;
    private const string ClassName = "MenusSpikeTray";

    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly JsonArray Events = [];
    private static uint _taskbarCreated;
    private static nint _hidden;
    private static nint _messageOnly;
    private static nint _icon;
    private static string _tip = "";
    private static Guid _guid;
    private static bool _useGuid;

    private static double Now => Math.Round(Clock.Elapsed.TotalMilliseconds, 1);

    /// <summary>tray &lt;out&gt; &lt;uid|guid&gt; &lt;guid or -&gt; &lt;kill|clean|interact&gt; &lt;tooltip&gt; [window: hidden|message]</summary>
    public static int Run(string[] args)
    {
        var output = args[1];
        _useGuid = args[2] == "guid";
        _guid = args[3] == "-" ? Guid.Empty : Guid.Parse(args[3]);
        var end = args[4];
        _tip = args[5];
        var owner = args.Length > 6 ? args[6] : "hidden";
        var result = new JsonObject { ["mode"] = "tray", ["identity"] = args[2], ["guid"] = args[3], ["end"] = end, ["owner"] = owner, ["exe"] = Environment.ProcessPath };

        _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
        CreateWindows();
        _icon = IconFromPng(out var pngBytes, out var size);
        result["pngBytes"] = pngBytes;
        result["iconSize"] = size;
        result["icon"] = _icon != 0;
        var window = owner == "message" ? _messageOnly : _hidden;
        result["window"] = (long)window;
        result["add"] = Add(window);
        result["rect"] = RectOf(window);
        result["registryAfterAdd"] = Registry();

        switch (end)
        {
            case "kill":
                Write(output, result);

                // As Task Manager ends a process: no cleanup at all.
                Process.GetCurrentProcess().Kill();
                return 0;
            case "clean":
                result["delete"] = Delete(window);
                result["rectAfterDelete"] = RectOf(window);
                break;
            case "interact":
                Interact(window, result);
                result["delete"] = Delete(window);
                break;
        }

        result["events"] = Events;
        Write(output, result);
        return 0;
    }

    /// <summary>rect &lt;out&gt; &lt;hwnd&gt; &lt;uid&gt; | rect &lt;out&gt; guid &lt;guid&gt;: whether Explorer still has that icon.</summary>
    public static int Rect(string[] args)
    {
        var identifier = Identifier(args);
        Rect rect;
        var hr = Shell_NotifyIconGetRect(&identifier, &rect);
        Write(args[1], new JsonObject { ["mode"] = "rect", ["of"] = string.Join(' ', args[2..]), ["hr"] = $"0x{hr:X8}", ["rect"] = hr == 0 ? rect.ToString() : null });
        return 0;
    }

    /// <summary>delete &lt;out&gt; &lt;hwnd&gt; &lt;uid&gt; | delete &lt;out&gt; guid &lt;guid&gt;: removing a dead process's icon.</summary>
    public static int DeleteOther(string[] args)
    {
        var data = new NotifyIconData { Size = (uint)sizeof(NotifyIconData) };
        if (args[2] == "guid")
        {
            data.Flags = NifGuid;
            data.Item = Guid.Parse(args[3]);
        }
        else
        {
            data.Window = (nint)long.Parse(args[2]);
            data.Id = uint.Parse(args[3]);
        }

        var ok = Shell_NotifyIconW(NimDelete, &data);
        var error = Marshal.GetLastPInvokeError();
        Write(args[1], new JsonObject { ["mode"] = "delete", ["of"] = string.Join(' ', args[2..]), ["ok"] = ok != 0, ["error"] = error });
        return 0;
    }

    /// <summary>registry &lt;out&gt;: the entries Settings lists under "Other system tray icons".</summary>
    public static int DumpRegistry(string[] args)
    {
        Write(args[1], new JsonObject { ["mode"] = "registry", ["entries"] = Registry() });
        return 0;
    }

    /// <summary>registry-delete &lt;out&gt; &lt;path part&gt;: removes the entries whose executable path contains it.</summary>
    public static int DeleteRegistry(string[] args)
    {
        var removed = new JsonArray();
        using var settings = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings", writable: true);
        foreach (var name in settings?.GetSubKeyNames() ?? [])
        {
            using var entry = settings!.OpenSubKey(name);
            var path = entry?.GetValue("ExecutablePath") as string ?? "";
            if (path.Contains(args[2], StringComparison.OrdinalIgnoreCase))
            {
                entry?.Dispose();
                settings.DeleteSubKeyTree(name);
                removed.Add($"{name} {path}");
            }
        }

        Write(args[1], new JsonObject { ["mode"] = "registry-delete", ["removed"] = removed, ["entriesAfter"] = Registry() });
        return 0;
    }

    /// <summary>promote &lt;out&gt; &lt;path part&gt;: sets IsPromoted, as the user does in Settings, so the icon shows on the taskbar.</summary>
    public static int Promote(string[] args)
    {
        var changed = new JsonArray();
        using var settings = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings", writable: true);
        foreach (var name in settings?.GetSubKeyNames() ?? [])
        {
            using var entry = settings!.OpenSubKey(name, writable: true);
            var path = entry?.GetValue("ExecutablePath") as string ?? "";
            if (path.Contains(args[2], StringComparison.OrdinalIgnoreCase))
            {
                entry!.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                changed.Add($"{name} {path}");
            }
        }

        Write(args[1], new JsonObject { ["mode"] = "promote", ["changed"] = changed });
        return 0;
    }

    /// <summary>explorer &lt;out&gt;: ends Explorer and starts it again, as after a crash, and waits for its taskbar.</summary>
    public static int RestartExplorer(string[] args)
    {
        var clock = Stopwatch.StartNew();
        foreach (var process in Process.GetProcessesByName("explorer"))
        {
            process.Kill();
            process.WaitForExit(5000);
        }

        Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
        while (FindWindowW("Shell_TrayWnd", null) == 0 && clock.ElapsedMilliseconds < 30_000)
        {
            Thread.Sleep(100);
        }

        Thread.Sleep(2000);
        Write(args[1], new JsonObject { ["mode"] = "explorer", ["taskbarBackMs"] = clock.ElapsedMilliseconds, ["entries"] = Registry() });
        return 0;
    }

    // ---- The icon --------------------------------------------------------------------------------------------

    private static void CreateWindows()
    {
        var name = Marshal.StringToHGlobalUni(ClassName);
        var windowClass = new WindowClass
        {
            Size = (uint)sizeof(WindowClass),
            Procedure = &Procedure,
            Instance = GetModuleHandleW(0),
            ClassName = (char*)name,
        };
        RegisterClassExW(&windowClass);

        // A top-level window never shown, which gets broadcasts such as TaskbarCreated, and a message-only one, which
        // gets no broadcast.
        _hidden = CreateWindowExW(0, ClassName, "menus spike tray", 0x80000000, 0, 0, 0, 0, 0, 0, GetModuleHandleW(0), 0);
        _messageOnly = CreateWindowExW(0, ClassName, "menus spike tray (message)", 0, 0, 0, 0, 0, HwndMessage, 0, GetModuleHandleW(0), 0);
    }

    private static nint IconFromPng(out int pngBytes, out int size)
    {
        size = GetSystemMetricsForDpi(49, GetDpiForWindow(_hidden) is var dpi and > 0 ? dpi : 96); // SM_CXSMICON
        using var bitmap = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Transparent);
            graphics.FillEllipse(Brushes.DodgerBlue, 2, 2, 28, 28);
            graphics.FillRectangle(Brushes.White, 10, 14, 12, 4);
        }

        using var png = new MemoryStream();
        bitmap.Save(png, ImageFormat.Png);
        var bytes = png.ToArray();
        pngBytes = bytes.Length;
        fixed (byte* bits = bytes)
        {
            // A PNG is a valid icon image since Vista: the resource bits are the PNG file itself.
            return CreateIconFromResourceEx(bits, (uint)bytes.Length, 1, 0x00030000, size, size, 0);
        }
    }

    private static NotifyIconData Data(nint window)
    {
        var data = new NotifyIconData
        {
            Size = (uint)sizeof(NotifyIconData),
            Window = window,
            Id = 1,
            Flags = NifMessage | NifIcon | NifTip | NifShowTip,
            CallbackMessage = CallbackMessage,
            Icon = _icon,
        };
        if (_useGuid)
        {
            data.Flags |= NifGuid;
            data.Item = _guid;
        }

        SetTip(ref data, _tip);
        return data;
    }

    private static JsonObject Add(nint window)
    {
        var data = Data(window);
        var ok = Shell_NotifyIconW(NimAdd, &data);
        var error = Marshal.GetLastPInvokeError();
        data.Version = NotifyIconVersion4;
        var version = Shell_NotifyIconW(NimSetVersion, &data);
        return new JsonObject { ["ok"] = ok != 0, ["error"] = error, ["version4"] = version != 0, ["at"] = Now };
    }

    private static JsonObject Delete(nint window)
    {
        var data = Data(window);
        var ok = Shell_NotifyIconW(NimDelete, &data);
        return new JsonObject { ["ok"] = ok != 0, ["error"] = Marshal.GetLastPInvokeError() };
    }

    private static string RectOf(nint window)
    {
        var identifier = new NotifyIconIdentifier { Size = (uint)sizeof(NotifyIconIdentifier), Window = window, Id = 1, Item = _useGuid ? _guid : Guid.Empty };
        Rect rect;
        var hr = Shell_NotifyIconGetRect(&identifier, &rect);
        return hr == 0 ? rect.ToString() : $"hr 0x{hr:X8}";
    }

    private static NotifyIconIdentifier Identifier(string[] args)
    {
        var identifier = new NotifyIconIdentifier { Size = (uint)sizeof(NotifyIconIdentifier) };
        if (args[2] == "guid")
        {
            identifier.Item = Guid.Parse(args[3]);
        }
        else
        {
            identifier.Window = (nint)long.Parse(args[2]);
            identifier.Id = uint.Parse(args[3]);
        }

        return identifier;
    }

    // ---- Interaction: a click, the menu, Explorer's restart -----------------------------------------------------

    private static void Interact(nint window, JsonObject result)
    {
        var worker = new Thread(() =>
        {
            Thread.Sleep(800);
            var rect = RectOf(window);
            result["rectBeforeClicks"] = rect;
            if (TryCentre(rect, out var x, out var y))
            {
                Win32.ClickAt(x, y, right: false);
                Thread.Sleep(800);
                Win32.ClickAt(x, y, right: true);
                Thread.Sleep(800);

                // The menu's second item, Pause, then Return.
                Win32.PressKeys(0x28, 0x28, 0x0D);
                Thread.Sleep(800);
            }

            // Explorer ends and starts again: who hears TaskbarCreated, and is the icon back once re-added?
            var restart = Stopwatch.StartNew();
            foreach (var process in Process.GetProcessesByName("explorer"))
            {
                process.Kill();
                process.WaitForExit(5000);
            }

            Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
            while (FindWindowW("Shell_TrayWnd", null) == 0 && restart.ElapsedMilliseconds < 30_000)
            {
                Thread.Sleep(100);
            }

            Thread.Sleep(4000);
            result["rectAfterExplorer"] = RectOf(window);
            PostMessageW(_hidden, WmApp + 2, 0, 0);
        }) { IsBackground = true };
        worker.Start();

        Msg message;
        while (GetMessageW(&message, 0, 0, 0) > 0)
        {
            TranslateMessage(&message);
            DispatchMessageW(&message);
        }

        result["readdWindow"] = (long)window;
    }

    private static bool TryCentre(string rect, out int x, out int y)
    {
        x = 0;
        y = 0;
        var parts = rect.Split(',');
        if (parts.Length != 4)
        {
            return false;
        }

        x = (int.Parse(parts[0]) + int.Parse(parts[2])) / 2;
        y = (int.Parse(parts[1]) + int.Parse(parts[3])) / 2;
        return true;
    }

    [UnmanagedCallersOnly]
    private static nint Procedure(nint window, uint message, nint wParam, nint lParam)
    {
        if (message == _taskbarCreated && _taskbarCreated != 0)
        {
            Events.Add(new JsonObject { ["event"] = "TaskbarCreated", ["window"] = window == _messageOnly ? "message-only" : "hidden", ["at"] = Now });

            // Shown again by the window that owns the icon.
            var data = Data(window);
            var ok = Shell_NotifyIconW(NimAdd, &data);
            data.Version = NotifyIconVersion4;
            Shell_NotifyIconW(NimSetVersion, &data);
            Events.Add(new JsonObject { ["event"] = "re-added", ["ok"] = ok != 0, ["at"] = Now });
            return 0;
        }

        if (message == CallbackMessage)
        {
            var code = (uint)(lParam & 0xFFFF);
            Events.Add(new JsonObject { ["event"] = $"callback 0x{code:X}", ["at"] = Now });
            if (code == WmContextMenu)
            {
                ShowMenu(window, (short)(wParam & 0xFFFF), (short)((wParam >> 16) & 0xFFFF));
            }

            return 0;
        }

        if (message == WmApp + 2)
        {
            PostQuitMessage(0);
            return 0;
        }

        return DefWindowProcW(window, message, wParam, lParam);
    }

    private static void ShowMenu(nint window, int x, int y)
    {
        var menu = CreatePopupMenu();
        AppendMenuW(menu, MfString, 1, "Open");
        AppendMenuW(menu, MfString, 2, "Pause monitoring");
        AppendMenuW(menu, MfSeparator, 0, null);
        AppendMenuW(menu, MfString, 3, "Quit");

        // The documented dance for a notification-area menu: the owner in the foreground, so the menu closes when the
        // user clicks elsewhere.
        var foreground = SetForegroundWindow(window);
        var shown = Now;
        var chosen = TrackPopupMenuEx(menu, TpmReturnCmd | TpmRightButton, x, y, window, 0);
        PostMessageW(window, 0, 0, 0);
        DestroyMenu(menu);
        Events.Add(new JsonObject { ["event"] = "tray menu", ["foreground"] = foreground != 0, ["anchor"] = $"{x},{y}", ["chosen"] = chosen, ["openMs"] = Now - shown });
    }

    private static JsonArray Registry()
    {
        var entries = new JsonArray();
        using var settings = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
        foreach (var name in settings?.GetSubKeyNames() ?? [])
        {
            using var entry = settings!.OpenSubKey(name);
            entries.Add(new JsonObject
            {
                ["key"] = name,
                ["path"] = entry?.GetValue("ExecutablePath") as string,
                ["uid"] = entry?.GetValue("UID") is int uid ? uid : null,
                ["guid"] = entry?.GetValue("IconGuid") as string,
                ["tip"] = entry?.GetValue("InitialTooltip") as string,
                ["promoted"] = entry?.GetValue("IsPromoted") is int promoted ? promoted : null,
            });
        }

        return entries;
    }

    private static void Write(string output, JsonObject result) =>
        File.WriteAllText(output, result.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
}
