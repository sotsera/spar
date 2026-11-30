using System.Runtime.InteropServices;
using Spar.Hosting;
using Spar.Linux.Interop;
using Spar.TrayIcons;

namespace Spar.Linux;

/// <summary>
/// The notification-area icon on Linux (decision "M3e's decide-first questions", item 8): a StatusNotifierItem with a
/// dbusmenu, exported on the session bus with GDBus, no library besides GLib's. It registers with the
/// <c>org.kde.StatusNotifierWatcher</c> whenever one appears (a panel's start or restart) and reports unavailable while
/// none is there. The icon is the app's PNG as ARGB pixels in network byte order (<c>IconPixmap</c>); no icon name, so a
/// panel draws the app's own. The item's bus name goes with the process, so a killed run leaves nothing behind.
/// Calls arrive on the main loop; a click runs the tray's activate action, a menu item's <c>clicked</c> its choice, and
/// what they run goes to the pool.
/// </summary>
internal sealed unsafe partial class LinuxTray : INativeTray
{
    private const string ItemPath = "/StatusNotifierItem";
    private const string MenuPath = "/MenuBar";
    private const string ItemInterface = "org.kde.StatusNotifierItem";
    private const string MenuInterface = "com.canonical.dbusmenu";
    private const string WatcherName = "org.kde.StatusNotifierWatcher";
    private const int CallTimeoutMilliseconds = 5_000;

    /// <summary>A number for each tray of the process, for its bus name: tests start several.</summary>
    private static int s_instances;

    private readonly string _appId;
    private readonly HostLog _log;
    private readonly string _busName;
    private readonly List<GCHandle> _handles = [];
    private SparTray? _tray;
    private nint _bus;
    private nint _node;
    private uint _itemRegistration;
    private uint _menuRegistration;
    private uint _owner;
    private uint _watch;
    private byte[] _pixmap = [];
    private int _width;
    private int _height;
    private uint _revision = 1;
    private volatile bool _available;
    private int _removed;

    public LinuxTray(string appId, HostLog log)
    {
        _appId = appId;
        _log = log;
        _busName = $"org.kde.StatusNotifierItem-{Environment.ProcessId}-{Interlocked.Increment(ref s_instances)}";
    }

    /// <summary>The item's bus name, which the watcher is given.</summary>
    public string BusName => _busName;

    public bool IsAvailable => _available;

    void INativeTray.Show(SparTray tray)
    {
        _tray = tray;
        Decode(tray.Icon.Span);
        nint error = 0;
        _bus = GLib.g_bus_get_sync(GLib.BusSession, 0, &error);
        if (_bus == 0)
        {
            _log.Warn($"tray: no session bus ({GLib.ErrorMessage(error)}); the tray is unavailable");
            GLib.g_error_free(error);
            return;
        }

        _node = GLib.g_dbus_node_info_new_for_xml(Introspection, &error);
        if (_node == 0)
        {
            _log.Warn($"tray: its interfaces did not parse: {GLib.ErrorMessage(error)}");
            GLib.g_error_free(error);
            return;
        }

        _itemRegistration = Register(ItemPath, ItemInterface);
        _menuRegistration = Register(MenuPath, MenuInterface);
        _owner = GLib.g_bus_own_name_on_connection(_bus, _busName, GLib.OwnNameDoNotQueue, 0, 0, 0, 0);
        _watch = GLib.g_bus_watch_name_on_connection(_bus, WatcherName, 0, &OnWatcherAppeared, &OnWatcherVanished, Handle(), &FreeHandle);
    }

    void INativeTray.Update()
    {
        if (_bus == 0 || Volatile.Read(ref _removed) == 1)
        {
            return;
        }

        var revision = Interlocked.Increment(ref _revision);
        Emit(ItemPath, ItemInterface, "NewToolTip", "()");
        Emit(MenuPath, MenuInterface, "LayoutUpdated", $"(uint32 {revision}, 0)");
    }

    void INativeTray.Remove()
    {
        if (Interlocked.Exchange(ref _removed, 1) == 1 || _bus == 0)
        {
            return;
        }

        _available = false;
        if (_watch != 0)
        {
            GLib.g_bus_unwatch_name(_watch);
        }

        if (_owner != 0)
        {
            GLib.g_bus_unown_name(_owner);
        }

        foreach (var registration in (ReadOnlySpan<uint>)[_itemRegistration, _menuRegistration])
        {
            if (registration != 0)
            {
                _ = GLib.g_dbus_connection_unregister_object(_bus, registration);
            }
        }

        if (_node != 0)
        {
            GLib.g_dbus_node_info_unref(_node);
        }

        GLib.g_object_unref(_bus);
        _log.Step("tray: the item is gone from the bus");
    }

    /// <summary>The PNG's pixels as the item's <c>IconPixmap</c> takes them: ARGB, not premultiplied, network byte order.</summary>
    private void Decode(ReadOnlySpan<byte> png)
    {
        nint texture;
        fixed (byte* data = png)
        {
            var bytes = GLib.g_bytes_new(data, (nuint)png.Length);
            nint error = 0;
            texture = GLib.gdk_texture_new_from_bytes(bytes, &error);
            GLib.g_bytes_unref(bytes);
            if (texture == 0)
            {
                _log.Warn($"tray: the icon's PNG did not decode: {GLib.ErrorMessage(error)}");
                GLib.g_error_free(error);
                return;
            }
        }

        try
        {
            _width = GLib.gdk_texture_get_width(texture);
            _height = GLib.gdk_texture_get_height(texture);
            var pixels = new byte[_width * _height * 4];
            fixed (byte* target = pixels)
            {
                GLib.gdk_texture_download(texture, target, (nuint)(_width * 4));
            }

            _pixmap = NetworkArgb(pixels);
        }
        finally
        {
            GLib.g_object_unref(texture);
        }
    }

    /// <summary>Cairo's premultiplied B, G, R, A (little-endian ARGB32) as A, R, G, B, not premultiplied.</summary>
    internal static byte[] NetworkArgb(ReadOnlySpan<byte> cairo)
    {
        var argb = new byte[cairo.Length];
        for (var i = 0; i + 3 < cairo.Length; i += 4)
        {
            var alpha = cairo[i + 3];
            argb[i] = alpha;
            if (alpha == 0)
            {
                continue;
            }

            argb[i + 1] = (byte)Math.Min(255, cairo[i + 2] * 255 / alpha);
            argb[i + 2] = (byte)Math.Min(255, cairo[i + 1] * 255 / alpha);
            argb[i + 3] = (byte)Math.Min(255, cairo[i] * 255 / alpha);
        }

        return argb;
    }

    private uint Register(string path, string interfaceName)
    {
        var vtable = new GLib.InterfaceVTable { MethodCall = &OnMethodCall, GetProperty = &OnGetProperty };
        nint error = 0;
        var info = GLib.g_dbus_node_info_lookup_interface(_node, interfaceName);
        var id = GLib.g_dbus_connection_register_object(_bus, path, info, &vtable, Handle(), &FreeHandle, &error);
        if (id == 0)
        {
            _log.Warn($"tray: {path} was not exported: {GLib.ErrorMessage(error)}");
            GLib.g_error_free(error);
        }

        return id;
    }

    /// <summary>A handle to this tray for one registration's callbacks; that registration frees it once they are over.</summary>
    private nint Handle() => GCHandle.ToIntPtr(GCHandle.Alloc(this));

    /// <summary>Asks the watcher to show the item; nobody waits for its answer, so the main loop is never held.</summary>
    private void RegisterWithWatcher()
    {
        var parameters = Parse($"({Quote(_busName)},)");
        GLib.g_dbus_connection_call(
            _bus, WatcherName, "/StatusNotifierWatcher", WatcherName, "RegisterStatusNotifierItem", parameters,
            0, 0, CallTimeoutMilliseconds, 0, 0, 0);
        GLib.g_variant_unref(parameters);
        _available = true;
        _log.Step("tray: registered with the watcher");
    }

    private void Emit(string path, string interfaceName, string signal, string parameters)
    {
        var value = Parse(parameters);
        _ = GLib.g_dbus_connection_emit_signal(_bus, null, path, interfaceName, signal, value, null);
        GLib.g_variant_unref(value);
    }

    /// <summary>A value from GVariant's text format, owned by the caller; the texts here are Spar's own, so parsing never fails.</summary>
    private static nint Parse(string text)
    {
        nint error = 0;
        var value = GLib.g_variant_parse(0, text, 0, 0, &error);
        if (value == 0)
        {
            var message = GLib.ErrorMessage(error);
            GLib.g_error_free(error);
            throw new InvalidOperationException($"The tray's value '{text}' did not parse: {message}");
        }

        return value;
    }

    private static LinuxTray? Of(nint data) => GCHandle.FromIntPtr(data).Target as LinuxTray;

    private static string Text(nint utf8) => Marshal.PtrToStringUTF8(utf8) ?? "";

    [UnmanagedCallersOnly]
    private static void OnWatcherAppeared(nint connection, nint name, nint owner, nint data) => Of(data)?.RegisterWithWatcher();

    [UnmanagedCallersOnly]
    private static void OnWatcherVanished(nint connection, nint name, nint data)
    {
        if (Of(data) is { } tray)
        {
            tray._available = false;
            tray._log.Step("tray: no watcher on the bus; the tray is unavailable");
        }
    }

    [UnmanagedCallersOnly]
    private static void FreeHandle(nint data) => GCHandle.FromIntPtr(data).Free();

    [UnmanagedCallersOnly]
    private static void OnMethodCall(nint connection, nint sender, nint path, nint interfaceName, nint method, nint parameters, nint invocation, nint data)
    {
        try
        {
            if (Of(data) is not { } tray)
            {
                GLib.g_dbus_method_invocation_return_dbus_error(invocation, "org.freedesktop.DBus.Error.Failed", "The tray is gone.");
                return;
            }

            var answer = Text(interfaceName) == ItemInterface
                ? tray.ItemCall(Text(method))
                : tray.MenuCall(Text(method), parameters);
            GLib.g_dbus_method_invocation_return_value(invocation, answer);
            if (answer != 0)
            {
                GLib.g_variant_unref(answer);
            }
        }
        catch (Exception exception)
        {
            GLib.g_dbus_method_invocation_return_dbus_error(invocation, "org.freedesktop.DBus.Error.Failed", exception.Message);
        }
    }

    [UnmanagedCallersOnly]
    private static nint OnGetProperty(nint connection, nint sender, nint path, nint interfaceName, nint property, nint* error, nint data)
    {
        try
        {
            if (Of(data) is not { } tray)
            {
                return 0;
            }

            return Text(interfaceName) == ItemInterface ? tray.ItemProperty(Text(property)) : MenuProperty(Text(property));
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>The item's methods: a left click activates; the others are the panel's own (it draws the dbusmenu).</summary>
    private nint ItemCall(string method)
    {
        if (method == "Activate")
        {
            _tray?.Activate();
        }

        return 0;
    }

    private nint ItemProperty(string property) => property switch
    {
        "Category" => Parse("'ApplicationStatus'"),
        "Id" => Parse(Quote(_appId)),
        "Title" => Parse(Quote(_tray?.Tooltip is { Length: > 0 } tip ? tip : _appId)),
        "Status" => Parse("'Active'"),
        "WindowId" => Parse("0"),
        "IconName" or "AttentionIconName" or "OverlayIconName" or "IconThemePath" => Parse("''"),
        "IconPixmap" => Pixmap(),
        "AttentionIconPixmap" or "OverlayIconPixmap" => Parse("@a(iiay) []"),
        "ToolTip" => Parse($"('', @a(iiay) [], {Quote(_tray?.Tooltip ?? "")}, '')"),
        "ItemIsMenu" => Parse("false"),
        "Menu" => Parse($"objectpath '{MenuPath}'"),
        _ => 0,
    };

    /// <summary>The icon as <c>a(iiay)</c>: one image at the PNG's own size, which the panel scales.</summary>
    private nint Pixmap()
    {
        if (_pixmap.Length == 0)
        {
            return Parse("@a(iiay) []");
        }

        var byteType = stackalloc byte[] { (byte)'y', 0 };
        var parts = stackalloc nint[3];
        parts[0] = GLib.g_variant_new_int32(_width);
        parts[1] = GLib.g_variant_new_int32(_height);
        fixed (byte* pixels = _pixmap)
        {
            parts[2] = GLib.g_variant_new_fixed_array(byteType, pixels, (nuint)_pixmap.Length, 1);
        }

        var image = GLib.g_variant_new_tuple(parts, 3);
        return GLib.g_variant_new_array(0, &image, 1);
    }

    private static nint MenuProperty(string property) => property switch
    {
        "Version" => Parse("uint32 3"),
        "TextDirection" => Parse("'ltr'"),
        "Status" => Parse("'normal'"),
        "IconThemePath" => Parse("@as []"),
        _ => 0,
    };

    /// <summary>A string in GVariant's text format: quoted, with its quote, backslash and control characters escaped.</summary>
    internal static string Quote(string text)
    {
        var quoted = new System.Text.StringBuilder(text.Length + 2).Append('\'');
        foreach (var c in text)
        {
            _ = c switch
            {
                '\'' => quoted.Append("\\'"),
                '\\' => quoted.Append("\\\\"),
                < ' ' => quoted.Append(System.Globalization.CultureInfo.InvariantCulture, $"\\u{(int)c:x4}"),
                _ => quoted.Append(c),
            };
        }

        return quoted.Append('\'').ToString();
    }
}
