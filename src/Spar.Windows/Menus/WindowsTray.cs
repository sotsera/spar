using System.Security.Cryptography;
using System.Text;
using Spar.AppWindows;
using Spar.Hosting;
using Spar.TrayIcons;
using Spar.Windows.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Spar.Windows;

/// <summary>
/// The notification-area icon on Windows (decision "The menus and tray design, from the menus-tray spike", items 1–3):
/// <c>Shell_NotifyIcon</c> with a GUID, owned by a hidden top-level window of the UI thread (a message-only one never
/// hears <c>TaskbarCreated</c>, so it would lose the icon when Explorer restarts). The icon is the app's PNG made at the
/// small icon size for the screen's scale, made again when the scale changes. A click runs the tray's activate action,
/// a right click opens its menu, both on the UI thread; what they run goes to the pool.
/// <list type="bullet">
/// <item>The GUID comes from the app's id alone in a Production build, so every update of the app keeps the one entry
/// Windows lists under "Other system tray icons"; in a Development or Test build from the app's id and the
/// executable's path, so it never takes the installed app's entry, and the build removes its own entry once its icon is
/// gone, leaving none behind.</item>
/// <item>A start deletes its GUID's icon before adding it: a killed run may have left one where Explorer keeps it.</item>
/// <item>The icon goes on every way out the process has: a close, Quit, the session's end, Ctrl+C, an unhandled
/// exception, the process's exit.</item>
/// </list>
/// </summary>
internal sealed unsafe class WindowsTray : INativeTray, IWindowMessages
{
    /// <summary>The icon's messages to its owner window (<c>WM_APP + 0x60</c>).</summary>
    private const uint CallbackMessage = PInvoke.WM_APP + 0x60;

    /// <summary><c>WM_DPICHANGED</c>: the owner's screen scale changed.</summary>
    private const uint DpiChanged = 0x02E0;

    /// <summary><c>WM_DISPLAYCHANGE</c>: the screens changed.</summary>
    private const uint DisplayChange = 0x007E;

    private const string SettingsKey = @"Control Panel\NotifyIconSettings";

    /// <summary>The namespace of Spar's tray GUIDs, for the name-based GUID of an app (RFC 9562, version 5).</summary>
    private static readonly Guid IdentityNamespace = new("5f1c3b0e-8a4d-4e7a-9c62-1d0b7a3e9f45");

    private readonly HostLog _log;
    private readonly bool _removesEntry;
    private UiThread? _ui;
    private SparTray? _tray;
    private HWND _owner;
    private nint _icon;
    private uint _taskbarCreated;
    private volatile bool _available;
    private int _removed;

    /// <param name="executable">The executable's path for a Development or Test build's own identity; null for a Production build.</param>
    public WindowsTray(string appId, string? executable, HostLog log)
    {
        _log = log;
        _removesEntry = executable is not null;
        Guid = IdentityOf(appId, executable);
    }

    /// <summary>The icon's identity, which Windows keeps its entry under.</summary>
    public Guid Guid { get; }

    public bool IsAvailable => _available;

    /// <summary>The GUID of an app's icon: from its id, and in a Development or Test build its executable's path too.</summary>
    internal static Guid IdentityOf(string appId, string? executable)
    {
        var name = executable is null ? appId : appId + "\n" + Path.GetFullPath(executable).ToUpperInvariant();
        var bytes = new byte[16 + Encoding.UTF8.GetByteCount(name)];
        _ = IdentityNamespace.TryWriteBytes(bytes, bigEndian: true, out _);
        Encoding.UTF8.GetBytes(name, bytes.AsSpan(16));
        var hash = SHA1.HashData(bytes);
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash.AsSpan(0, 16), bigEndian: true);
    }

    /// <summary>The UI thread the icon's owner window lives on, before <see cref="INativeTray.Show"/>.</summary>
    public void Attach(UiThread ui) => _ui = ui;

    void INativeTray.Show(SparTray tray)
    {
        _tray = tray;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Remove();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => Remove();
        _ui?.Post(Create, "tray");
    }

    void INativeTray.Update() => _ui?.Post(() => Notify(NotifyIcon.Modify, NotifyIcon.FlagTip | NotifyIcon.FlagShowTip), "tray update");

    void INativeTray.Remove() => Remove();

    public LRESULT? OnMessage(HWND window, uint message, WPARAM wParam, LPARAM lParam)
    {
        if (message == CallbackMessage)
        {
            OnIconMessage((uint)(lParam.Value & 0xFFFF), wParam);
            return new LRESULT(0);
        }

        if (message == _taskbarCreated && _taskbarCreated != 0)
        {
            // Explorer started again: its new taskbar has no icon of ours.
            _log.Step("tray: the taskbar was created again; adding the icon");
            AddIcon();
            return new LRESULT(0);
        }

        if (message is DpiChanged or DisplayChange && _available)
        {
            MakeIcon();
            Notify(NotifyIcon.Modify, NotifyIcon.FlagIcon);
        }

        return null;
    }

    /// <summary>The hidden owner window and the icon (UI thread).</summary>
    private void Create()
    {
        if (Volatile.Read(ref _removed) == 1)
        {
            return;
        }

        _owner = _ui!.CreateWindow("Spar tray", WINDOW_STYLE.WS_OVERLAPPED, null, this, WINDOW_EX_STYLE.WS_EX_TOOLWINDOW);
        _taskbarCreated = PInvoke.RegisterWindowMessage("TaskbarCreated");
        AddIcon();
    }

    /// <summary>Deletes a killed run's icon of this GUID, then adds this run's (UI thread).</summary>
    private void AddIcon()
    {
        _ = Notify(NotifyIcon.Delete, 0);
        MakeIcon();
        var added = Notify(NotifyIcon.Add, NotifyIcon.FlagMessage | NotifyIcon.FlagIcon | NotifyIcon.FlagTip | NotifyIcon.FlagShowTip);
        var versioned = added && Notify(NotifyIcon.SetVersion, 0);
        _available = added;
        _log.Step($"tray: icon {(added ? "added" : "not added, the taskbar has no notification area now")}{(added && !versioned ? ", version 4 refused" : "")}");
    }

    /// <summary>The app's PNG as an icon of the small icon size at the owner's scale; the previous one is destroyed.</summary>
    private void MakeIcon()
    {
        var png = _tray!.Icon.Span;
        var dpi = _owner.IsNull ? 96u : PInvoke.GetDpiForWindow(_owner);
        var size = PInvoke.GetSystemMetricsForDpi(SYSTEM_METRICS_INDEX.SM_CXSMICON, dpi == 0 ? 96u : dpi);
        HICON made;
        fixed (byte* bits = png)
        {
            made = PInvoke.CreateIconFromResourceEx(bits, (uint)png.Length, true, 0x00030000, size, size, IMAGE_FLAGS.LR_DEFAULTCOLOR);
        }

        if (made.IsNull)
        {
            _log.Warn("tray: the icon's PNG could not be made into an icon");
            return;
        }

        var old = _icon;
        _icon = made;
        if (old != 0)
        {
            _ = PInvoke.DestroyIcon(new HICON(old));
        }
    }

    /// <summary>One <c>Shell_NotifyIcon</c> call for this GUID, with the tooltip and the icon as they are now.</summary>
    private bool Notify(uint message, uint flags)
    {
        var data = new NotifyIcon.Data
        {
            Size = (uint)sizeof(NotifyIcon.Data),
            Window = (nint)_owner.Value,
            Flags = flags | NotifyIcon.FlagGuid,
            CallbackMessage = CallbackMessage,
            Icon = _icon,
            Guid = Guid,
            Version = message == NotifyIcon.SetVersion ? NotifyIcon.Version4 : 0,
        };
        if ((flags & NotifyIcon.FlagTip) != 0)
        {
            var tip = _tray?.Tooltip ?? "";
            var length = Math.Min(tip.Length, NotifyIcon.TipLength - 1);
            tip.AsSpan(0, length).CopyTo(new Span<char>(data.Tip, NotifyIcon.TipLength));
        }

        return NotifyIcon.Shell_NotifyIcon(message, &data);
    }

    /// <summary>A click (<c>NIN_SELECT</c>, Enter's <c>NIN_KEYSELECT</c>) or the menu's request (<c>WM_CONTEXTMENU</c>), UI thread.</summary>
    private void OnIconMessage(uint kind, WPARAM point)
    {
        if (_tray is not { } tray)
        {
            return;
        }

        if (kind is NotifyIcon.Select or NotifyIcon.KeySelect)
        {
            tray.Activate();
        }
        else if (kind == PInvoke.WM_CONTEXTMENU)
        {
            var x = (short)(point.Value & 0xFFFF);
            var y = (short)((point.Value >> 16) & 0xFFFF);
            ShowMenu(tray, x, y);
        }
    }

    /// <summary>
    /// The menu at the icon's anchor: the owner takes the foreground first, so the menu closes when the user clicks
    /// elsewhere, and the null message after it lets the next menu open at once (UI thread).
    /// </summary>
    private void ShowMenu(SparTray tray, int x, int y)
    {
        var ids = new List<string>();
        var menu = AppWindow.BuildMenu(tray.Menu(), ids);
        try
        {
            _ = PInvoke.SetForegroundWindow(_owner);
            var flags = TRACK_POPUP_MENU_FLAGS.TPM_RETURNCMD | TRACK_POPUP_MENU_FLAGS.TPM_RIGHTBUTTON;
            var chosen = (int)PInvoke.TrackPopupMenuEx(menu, (uint)flags, x, y, _owner, null);
            _ = PInvoke.PostMessage(_owner, PInvoke.WM_NULL, default, default);
            if (chosen > 0 && chosen <= ids.Count)
            {
                tray.Choose(ids[chosen - 1]);
            }
        }
        finally
        {
            _ = PInvoke.DestroyMenu(menu);
        }
    }

    /// <summary>Removes the icon, once, from any thread; a Development or Test build then removes its own entry.</summary>
    private void Remove()
    {
        if (Interlocked.Exchange(ref _removed, 1) == 1)
        {
            return;
        }

        _available = false;
        if (_tray is null)
        {
            return;
        }

        // By its GUID, which needs no owner window: the window's thread may have ended already.
        _ = Notify(NotifyIcon.Delete, 0);
        if (_icon != 0)
        {
            _ = PInvoke.DestroyIcon(new HICON(_icon));
            _icon = 0;
        }

        if (_removesEntry)
        {
            RemoveEntry(Guid);
        }
    }

    /// <summary>
    /// Deletes the entries Windows keeps under "Other system tray icons" for this GUID only
    /// (<c>HKCU\Control Panel\NotifyIconSettings</c>): a Development or Test build's, whose GUID no other app has.
    /// </summary>
    internal static int RemoveEntry(Guid guid)
    {
        var name = guid.ToString("B").ToUpperInvariant();
        var removed = 0;
        using var settings = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(SettingsKey, writable: true);
        foreach (var key in settings?.GetSubKeyNames() ?? [])
        {
            string? value;
            using (var entry = settings!.OpenSubKey(key))
            {
                value = entry?.GetValue("IconGuid") as string;
            }

            if (string.Equals(value, name, StringComparison.OrdinalIgnoreCase))
            {
                settings.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
                removed++;
            }
        }

        return removed;
    }
}
