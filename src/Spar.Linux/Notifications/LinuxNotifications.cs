using System.Runtime.InteropServices;
using Spar.Hosting;
using Spar.Linux.Interop;
using Spar.Linux.SystemServices;
using Spar.Notifications;

namespace Spar.Linux.Notifications;

/// <summary>
/// The app's notifications on Linux (<c>docs/app-model.md</c> 3.26; decision "The registration spike's proposals",
/// items 8 and 9). Outside a Flatpak, the notification server's <c>Notify</c>, with the app's desktop entry as a hint:
/// a click comes back as the server's <c>ActionInvoked</c> signal, so it reaches only a running app. Inside a Flatpak,
/// where the sandbox refuses <c>Notify</c>, the notification portal: the app owns its id's bus name and exports
/// <c>org.freedesktop.Application</c>, whose <c>ActivateAction</c> a click calls, also on an app D-Bus starts for it
/// through the Flatpak's exported service file. Calls that wait for an answer run on the thread pool; the signals and
/// the exported object's calls come on the main loop (set up from a thread with no context of its own) and only queue
/// the click.
/// </summary>
internal sealed class LinuxNotifications : INativeNotifications, IDisposable
{
    private const string Server = "org.freedesktop.Notifications";
    private const string ServerPath = "/org/freedesktop/Notifications";
    private const string Portal = "org.freedesktop.portal.Desktop";
    private const string PortalPath = "/org/freedesktop/portal/desktop";
    private const string PortalInterface = "org.freedesktop.portal.Notification";
    private const string ApplicationInterface = "org.freedesktop.Application";

    private const string Introspection = """
        <node>
          <interface name="org.freedesktop.Application">
            <method name="Activate"><arg type="a{sv}" name="platform_data" direction="in"/></method>
            <method name="Open"><arg type="as" name="uris" direction="in"/><arg type="a{sv}" name="platform_data" direction="in"/></method>
            <method name="ActivateAction">
              <arg type="s" name="action_name" direction="in"/>
              <arg type="av" name="parameter" direction="in"/>
              <arg type="a{sv}" name="platform_data" direction="in"/>
            </method>
          </interface>
        </node>
        """;

    private readonly string _appId;
    private string _appName;
    private readonly bool _portal;
    private readonly HostLog _log;
    private readonly Lock _gate = new();

    // fdo: the server's id of each shown notification that has an id of the app's, the app's id (or null) of each one
    // this process showed by the server's, and the activation token a click brought before its action.
    private readonly Dictionary<string, uint> _shown = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, string?> _ids = [];
    private readonly Dictionary<uint, string> _tokens = [];

    private nint _bus;
    private string? _noBus;
    private (bool Markup, bool Actions)? _capabilities;
    private Action<NotificationActivation, string?>? _clicked;
    private Action<string?>? _activated;
    private int _firstClickStartedApp;
    private uint _invoked;
    private uint _token;
    private uint _closed;
    private nint _node;
    private uint _registration;
    private uint _owner;
    private bool _disposed;

    public LinuxNotifications(string appId, string appName, bool portal, HostLog log)
    {
        _appId = appId;
        _appName = appName;
        _portal = portal;
        _log = log;
    }

    /// <summary>Linux keeps nothing of a notification after it is gone, so every run may show them.</summary>
    public string? Unavailable => null;

    public Task<Result<NotificationError>> ShowAsync(Notification notification, CancellationToken cancellationToken) =>
        Task.Run(() => Show(notification), cancellationToken);

    public Task RemoveAsync(string id, CancellationToken cancellationToken) =>
        Task.Run(() => Remove(id), cancellationToken);

    /// <summary>
    /// Starts listening for clicks, on the thread pool once the services exist: <paramref name="clicked"/> gets each
    /// click with the activation token that lets the window take the focus, <paramref name="activated"/> the portal's
    /// plain activation. <paramref name="startedByActivation"/>: D-Bus started this process for a click, which then
    /// reports <see cref="NotificationActivation.IsFirstLaunch"/>.
    /// </summary>
    public void Start(string appName, Action<NotificationActivation, string?> clicked, Action<string?> activated, bool startedByActivation)
    {
        _appName = appName;
        _clicked = clicked;
        _activated = activated;
        _firstClickStartedApp = startedByActivation ? 1 : 0;
        if (Bus() == 0)
        {
            _log.Warn($"Notifications: no session bus ({_noBus}); none is shown and no click arrives.");
            return;
        }

        if (_portal)
        {
            Export();
            return;
        }

        unsafe
        {
            _invoked = Subscribe("ActionInvoked", &OnActionInvoked);
            _token = Subscribe("ActivationToken", &OnActivationToken);
            _closed = Subscribe("NotificationClosed", &OnNotificationClosed);
        }

        _log.Info("Notifications: through the notification server; clicks reach this process while it runs.");
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        if (_bus == 0)
        {
            return;
        }

        // The name first, so D-Bus starts a new process for a later click rather than calling this one.
        if (_owner != 0)
        {
            GLib.g_bus_unown_name(_owner);
        }

        if (_registration != 0)
        {
            _ = GLib.g_dbus_connection_unregister_object(_bus, _registration);
        }

        if (_node != 0)
        {
            GLib.g_dbus_node_info_unref(_node);
        }

        foreach (var subscription in (ReadOnlySpan<uint>)[_invoked, _token, _closed])
        {
            if (subscription != 0)
            {
                GLib.g_dbus_connection_signal_unsubscribe(_bus, subscription);
            }
        }

        GLib.g_object_unref(_bus);
        _bus = 0;
    }

    /// <summary>
    /// The click a server's action key reports for a notification this process showed with <paramref name="shownId"/>:
    /// the body's key, or a button's of that same notification; null for anything else.
    /// </summary>
    internal static NotificationActivation? ServerClick(string key, string? shownId)
    {
        if (key == NotificationMessages.DefaultAction)
        {
            return new NotificationActivation(shownId, null, isFirstLaunch: false);
        }

        // A button's key names its notification too: it must be the one the server says was clicked.
        if (NotificationArguments.Read(key) is not (var id, { } button) || !string.Equals(id, shownId, StringComparison.Ordinal))
        {
            return null;
        }

        return new NotificationActivation(id, button, isFirstLaunch: false);
    }

    /// <summary>The click a portal action reports: Spar's one action with a target <see cref="NotificationArguments"/> wrote; null otherwise.</summary>
    internal static NotificationActivation? PortalClick(string action, string? target, bool isFirstLaunch)
    {
        if (action != NotificationMessages.PortalAction || NotificationArguments.Read(target) is not var (id, button))
        {
            return null;
        }

        return new NotificationActivation(id, button, isFirstLaunch);
    }

    private Result<NotificationError> Show(Notification notification)
    {
        if (Bus() == 0)
        {
            return new NotificationError.Failed($"There is no session bus: {_noBus}.");
        }

        return _portal ? ShowThroughPortal(notification) : ShowThroughServer(notification);
    }

    private Result<NotificationError> ShowThroughPortal(Notification notification)
    {
        var id = notification.Id ?? "spar-" + Guid.NewGuid().ToString("N");
        var reply = Call(Portal, PortalPath, PortalInterface, "AddNotification", NotificationMessages.AddNotification(id, notification), out var problem);
        if (reply == 0)
        {
            return new NotificationError.Failed($"The notification portal refused it: {problem}.");
        }

        GLib.g_variant_unref(reply);
        return Result.Success;
    }

    private Result<NotificationError> ShowThroughServer(Notification notification)
    {
        if (Capabilities(out var problem) is not var (markup, actions))
        {
            return new NotificationError.Failed($"No notification server answered: {problem}.");
        }

        uint replaces = 0;
        lock (_gate)
        {
            if (notification.Id is { } shownId && _shown.TryGetValue(shownId, out var shown))
            {
                replaces = shown;
            }
        }

        var parameters = NotificationMessages.Notify(_appName, replaces, notification, _appId, markup, actions);
        var reply = Call(Server, ServerPath, Server, "Notify", parameters, out problem);
        if (reply == 0)
        {
            return new NotificationError.Failed($"The notification server refused it: {problem}.");
        }

        var serverId = FirstUInt32(reply);
        GLib.g_variant_unref(reply);
        lock (_gate)
        {
            if (replaces != 0 && replaces != serverId)
            {
                _ids.Remove(replaces);
            }

            if (notification.Id is { } id)
            {
                _shown[id] = serverId;
            }

            _ids[serverId] = notification.Id;
        }

        return Result.Success;
    }

    private void Remove(string id)
    {
        if (Bus() == 0)
        {
            return;
        }

        if (_portal)
        {
            Release(Call(Portal, PortalPath, PortalInterface, "RemoveNotification", $"({NotificationMessages.Quote(id)},)", out _));
            return;
        }

        uint serverId;
        lock (_gate)
        {
            if (!_shown.Remove(id, out serverId))
            {
                return;
            }

            _ids.Remove(serverId);
        }

        Release(Call(Server, ServerPath, Server, "CloseNotification", $"(uint32 {serverId},)", out _));
    }

    /// <summary>What the server shows: markup in the body (escaped then), and actions (buttons sent then); cached once read.</summary>
    private (bool Markup, bool Actions)? Capabilities(out string problem)
    {
        problem = "";
        lock (_gate)
        {
            if (_capabilities is { } known)
            {
                return known;
            }
        }

        var reply = Call(Server, ServerPath, Server, "GetCapabilities", "()", out problem);
        if (reply == 0)
        {
            return null;
        }

        var names = Strings(reply);
        GLib.g_variant_unref(reply);
        var capabilities = (names.Contains("body-markup"), names.Contains("actions"));
        lock (_gate)
        {
            _capabilities = capabilities;
        }

        _log.Info($"Notifications: the server shows {(capabilities.Item2 ? "actions" : "no actions")}, {(capabilities.Item1 ? "markup" : "plain text")}.");
        return capabilities;
    }

    /// <summary>The portal's side: the exported application object, then its name, so a click finds it once D-Bus does.</summary>
    private unsafe void Export()
    {
        nint error = 0;
        _node = GLib.g_dbus_node_info_new_for_xml(Introspection, &error);
        if (_node == 0)
        {
            _log.Warn($"Notifications: the application interface did not parse: {DBus.TakeError(error)}");
            return;
        }

        var vtable = new GLib.InterfaceVTable { MethodCall = &OnMethodCall };
        var info = GLib.g_dbus_node_info_lookup_interface(_node, ApplicationInterface);
        var self = GCHandle.ToIntPtr(GCHandle.Alloc(this));
        _registration = GLib.g_dbus_connection_register_object(
            _bus, NotificationMessages.ObjectPath(_appId), info, &vtable, self, &FreeHandle, &error);
        if (_registration == 0)
        {
            _log.Warn($"Notifications: the application object was not exported, so no click arrives: {DBus.TakeError(error)}");
            return;
        }

        _owner = GLib.g_bus_own_name_on_connection(_bus, _appId, GLib.OwnNameDoNotQueue, 0, 0, 0, 0);
        _log.Info("Notifications: through the notification portal; clicks reach the app's bus name.");
    }

    /// <summary>The shared session bus, taken once; 0 with <see cref="_noBus"/> when there is none.</summary>
    private nint Bus()
    {
        lock (_gate)
        {
            if (_bus == 0 && _noBus is null && !_disposed)
            {
                _bus = DBus.Bus(GLib.BusSession, out var problem);
                _noBus = _bus == 0 ? problem : null;
            }

            return _bus;
        }
    }

    /// <summary>A call with parameters in GVariant's text format, which is Spar's own and always parses; its owned reply, or 0.</summary>
    private nint Call(string name, string path, string iface, string method, string parameters, out string problem)
    {
        // A parsed value is not floating: the call takes its own reference, and this one is dropped after it.
        var value = GLib.Parse(parameters);
        var reply = DBus.Call(_bus, name, path, iface, method, value, out problem);
        GLib.g_variant_unref(value);
        return reply;
    }

    private unsafe uint Subscribe(string signal, delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint, void> callback)
    {
        var self = GCHandle.ToIntPtr(GCHandle.Alloc(this));
        return GLib.g_dbus_connection_signal_subscribe(
            _bus, Server, Server, signal, ServerPath, null!, 0, callback, self, (nint)(delegate* unmanaged<nint, void>)&FreeHandle);
    }

    /// <summary>The server's <c>ActionInvoked(u, s)</c>, on the main loop: a click on one of this process's notifications.</summary>
    private void ActionInvoked(uint serverId, string key)
    {
        string? id;
        string? token;
        lock (_gate)
        {
            if (!_ids.TryGetValue(serverId, out id))
            {
                return;
            }

            _tokens.Remove(serverId, out token);
        }

        if (ServerClick(key, id) is { } activation)
        {
            _clicked?.Invoke(activation, token);
        }
        else
        {
            _log.Warn("A notification's click was dropped: its action is not one Spar sent.");
        }
    }

    private void Closed(uint serverId)
    {
        lock (_gate)
        {
            if (_ids.Remove(serverId, out var id) && id is not null && _shown.TryGetValue(id, out var shown) && shown == serverId)
            {
                _shown.Remove(id);
            }

            _tokens.Remove(serverId);
        }
    }

    /// <summary><c>org.freedesktop.Application</c>'s methods, on the main loop: the portal's clicks and activations.</summary>
    private void ApplicationCall(string method, nint parameters)
    {
        switch (method)
        {
            case "ActivateAction":
                var action = ChildString(parameters, 0) ?? "";
                var token = PlatformToken(parameters, 2);
                var first = Interlocked.Exchange(ref _firstClickStartedApp, 0) == 1;
                if (PortalClick(action, Target(parameters), first) is { } activation)
                {
                    _clicked?.Invoke(activation, token);
                }
                else
                {
                    _log.Warn($"A notification's click was dropped: the action '{action}' is not one Spar sent.");
                }

                break;
            case "Activate":
                _activated?.Invoke(PlatformToken(parameters, 0));
                break;
            default:
                // Open: the app's links and files come through its desktop file's Exec, never through D-Bus.
                _activated?.Invoke(PlatformToken(parameters, 1));
                break;
        }
    }

    /// <summary>The string target of <c>ActivateAction</c>'s <c>av</c>; null when there is none or it is not a string.</summary>
    private static string? Target(nint parameters)
    {
        var list = GLib.g_variant_get_child_value(parameters, 1);
        try
        {
            if (GLib.g_variant_n_children(list) == 0)
            {
                return null;
            }

            var boxed = GLib.g_variant_get_child_value(list, 0);
            var inner = GLib.g_variant_get_variant(boxed);
            GLib.g_variant_unref(boxed);
            try
            {
                return StringOf(inner);
            }
            finally
            {
                GLib.g_variant_unref(inner);
            }
        }
        finally
        {
            GLib.g_variant_unref(list);
        }
    }

    /// <summary>The platform data's activation token (Wayland) or startup id (X11), for the window's focus.</summary>
    private static unsafe string? PlatformToken(nint parameters, nuint index)
    {
        var data = GLib.g_variant_get_child_value(parameters, index);
        var stringType = stackalloc byte[] { (byte)'s', 0 };
        try
        {
            foreach (var key in (string[])["activation-token", "desktop-startup-id"])
            {
                var value = GLib.g_variant_lookup_value(data, key, stringType);
                if (value != 0)
                {
                    var token = Text(GLib.g_variant_get_string(value, null));
                    GLib.g_variant_unref(value);
                    if (token.Length > 0)
                    {
                        return token;
                    }
                }
            }

            return null;
        }
        finally
        {
            GLib.g_variant_unref(data);
        }
    }

    private static string? ChildString(nint parameters, nuint index)
    {
        var child = GLib.g_variant_get_child_value(parameters, index);
        try
        {
            return StringOf(child);
        }
        finally
        {
            GLib.g_variant_unref(child);
        }
    }

    /// <summary>The text of a borrowed <c>s</c> value; null when it is of another type.</summary>
    private static unsafe string? StringOf(nint variant)
    {
        var stringType = stackalloc byte[] { (byte)'s', 0 };
        return GLib.g_variant_is_of_type(variant, stringType) != 0 ? Text(GLib.g_variant_get_string(variant, null)) : null;
    }

    private static uint FirstUInt32(nint reply)
    {
        var child = GLib.g_variant_get_child_value(reply, 0);
        var value = GLib.g_variant_get_uint32(child);
        GLib.g_variant_unref(child);
        return value;
    }

    /// <summary>The strings of a reply's first child, an <c>as</c>.</summary>
    private static unsafe HashSet<string> Strings(nint reply)
    {
        var list = GLib.g_variant_get_child_value(reply, 0);
        var strings = new HashSet<string>(StringComparer.Ordinal);
        var count = GLib.g_variant_n_children(list);
        for (nuint i = 0; i < count; i++)
        {
            var item = GLib.g_variant_get_child_value(list, i);
            strings.Add(Text(GLib.g_variant_get_string(item, null)));
            GLib.g_variant_unref(item);
        }

        GLib.g_variant_unref(list);
        return strings;
    }

    private static void Release(nint reply)
    {
        if (reply != 0)
        {
            GLib.g_variant_unref(reply);
        }
    }

    private static string Text(nint utf8) => Marshal.PtrToStringUTF8(utf8) ?? "";

    private static LinuxNotifications? Of(nint data) => GCHandle.FromIntPtr(data).Target as LinuxNotifications;

    [UnmanagedCallersOnly]
    private static void FreeHandle(nint data) => GCHandle.FromIntPtr(data).Free();

    [UnmanagedCallersOnly]
    private static void OnActionInvoked(nint connection, nint sender, nint path, nint iface, nint signal, nint parameters, nint data)
    {
        try
        {
            if (Of(data) is { } notifications)
            {
                notifications.ActionInvoked(FirstUInt32(parameters), ChildString(parameters, 1) ?? "");
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Spar: a notification's click could not be handled: {exception}");
        }
    }

    [UnmanagedCallersOnly]
    private static void OnActivationToken(nint connection, nint sender, nint path, nint iface, nint signal, nint parameters, nint data)
    {
        try
        {
            if (Of(data) is { } notifications && ChildString(parameters, 1) is { Length: > 0 } token)
            {
                var serverId = FirstUInt32(parameters);
                lock (notifications._gate)
                {
                    if (notifications._ids.ContainsKey(serverId))
                    {
                        notifications._tokens[serverId] = token;
                    }
                }
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Spar: a notification's activation token could not be read: {exception}");
        }
    }

    [UnmanagedCallersOnly]
    private static void OnNotificationClosed(nint connection, nint sender, nint path, nint iface, nint signal, nint parameters, nint data)
    {
        try
        {
            Of(data)?.Closed(FirstUInt32(parameters));
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Spar: a closed notification could not be forgotten: {exception}");
        }
    }

    [UnmanagedCallersOnly]
    private static void OnMethodCall(nint connection, nint sender, nint path, nint iface, nint method, nint parameters, nint invocation, nint data)
    {
        try
        {
            Of(data)?.ApplicationCall(Text(method), parameters);
            GLib.g_dbus_method_invocation_return_value(invocation, 0);
        }
        catch (Exception exception)
        {
            GLib.g_dbus_method_invocation_return_dbus_error(invocation, "org.freedesktop.DBus.Error.Failed", exception.Message);
        }
    }
}
