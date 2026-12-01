using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;
using Spar.Hosting;
using Spar.Linux;
using Spar.Linux.Interop;
using Spar.TrayIcons;

namespace Spar.WindowTests;

/// <summary>
/// The Linux host's tray for real, on the window tests' private session bus (decision "M3e's decide-first questions",
/// item 8): a fake <c>org.kde.StatusNotifierWatcher</c> in the test takes the item's registration, and the test calls
/// the item as a panel does: its properties (the id, the tooltip, the icon's pixels at the PNG's size), the dbusmenu's
/// layout, a <c>clicked</c> event and <c>EventGroup</c>, <c>Activate</c>. The item registers again when a watcher comes
/// back, reports unavailable while none is there, and leaves the bus when removed. A window opens first, so the private
/// session (and the main loop, which answers the bus) exists.
/// </summary>
[SupportedOSPlatform("linux")]
[Trait("Surface", "Window")]
public sealed class LinuxTrayTests
{
    private const string Png = TrayTests.Png;

    private const string WatcherXml = """
        <node>
          <interface name="org.kde.StatusNotifierWatcher">
            <method name="RegisterStatusNotifierItem"><arg name="service" type="s" direction="in"/></method>
          </interface>
        </node>
        """;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_item_registers_with_the_watcher_and_answers_a_panel()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The Linux host's tray.");
        await using var host = await HostPage.OpenAsync();
        var bus = SessionBus();
        var watcher = new FakeWatcher(bus);
        var (tray, native, windows, notes) = StartTray();
        try
        {
            await UntilAsync(() => watcher.Registered.Contains(native.BusName) && tray.IsAvailable, "the item registered with the watcher");

            var properties = Print(Call(bus, native.BusName, "/StatusNotifierItem", "org.freedesktop.DBus.Properties", "GetAll", "('org.kde.StatusNotifierItem',)"));
            Assert.Contains("'Id': <'com.example.SparTrayTests'>", properties, StringComparison.Ordinal);
            Assert.Contains("'ToolTip': <('', @a(iiay) [], 'Spar tests', '')>", properties, StringComparison.Ordinal);
            Assert.Contains("'IconPixmap': <[(32, 32,", properties, StringComparison.Ordinal);
            Assert.Contains("'Menu': <objectpath '/MenuBar'>", properties, StringComparison.Ordinal);

            var layout = Print(Call(bus, native.BusName, "/MenuBar", "com.canonical.dbusmenu", "GetLayout", "(0, -1, @as [])"));
            Assert.Contains("'label': <'Open'>", layout, StringComparison.Ordinal);
            Assert.Contains("'label': <'Note it'>", layout, StringComparison.Ordinal);
            Assert.Contains("'type': <'separator'>", layout, StringComparison.Ordinal);

            _ = Call(bus, native.BusName, "/MenuBar", "com.canonical.dbusmenu", "Event", "(2, 'clicked', <0>, uint32 0)");
            _ = Call(bus, native.BusName, "/MenuBar", "com.canonical.dbusmenu", "EventGroup", "([(2, 'clicked', <0>, uint32 0)],)");
            _ = Call(bus, native.BusName, "/StatusNotifierItem", "org.kde.StatusNotifierItem", "Activate", "(0, 0)");
            await UntilAsync(() => notes.Count == 2 && windows.Focused == 1, "the item and the click ran");

            tray.SetTooltip("Spar tests: busy");
            tray.SetChecked("note", true);
            var changed = Print(Call(bus, native.BusName, "/StatusNotifierItem", "org.freedesktop.DBus.Properties", "Get", "('org.kde.StatusNotifierItem', 'ToolTip')"));
            var relaid = Print(Call(bus, native.BusName, "/MenuBar", "com.canonical.dbusmenu", "GetLayout", "(0, -1, @as [])"));
            Assert.Contains("'Spar tests: busy'", changed, StringComparison.Ordinal);
            Assert.Contains("'toggle-state': <1>", relaid, StringComparison.Ordinal);
            Assert.StartsWith("(uint32 3,", relaid, StringComparison.Ordinal);

            // A panel's restart: the watcher goes, the item is unavailable, and registers again with the new one.
            watcher.Dispose();
            await UntilAsync(() => !tray.IsAvailable, "the tray saw the watcher go");
            watcher = new FakeWatcher(bus);
            await UntilAsync(() => watcher.Registered.Contains(native.BusName) && tray.IsAvailable, "the item registered again");
        }
        finally
        {
            tray.Stop();
            watcher.Dispose();
        }

        await UntilAsync(() => !HasOwner(bus, native.BusName), "the item left the bus");
        GLib.g_object_unref(bus);
    }

    private static (SparTray Tray, LinuxTray Native, FakeWindows Windows, List<string> Notes) StartTray()
    {
        var notes = new List<string>();
        var windows = new FakeWindows();
        var builder = new SparBuilder([]);
        builder.Tray(t => t.Icon("tray.png").Tooltip("Spar tests").Menu(m => m
            .Item("Open", TrayAction.ShowWindow)
            .Item<List<string>>("note", "Note it", list => { lock (list) { list.Add("note"); } })
            .Separator()
            .Item("Quit", TrayAction.Quit)));
        builder.TrayOptions!.IconPng = Convert.FromBase64String(Png);
        var native = new LinuxTray("com.example.SparTrayTests", new HostLog(standardError: false));
        builder.Services.AddSingleton(notes);
        builder.Services.AddSingleton<IWindows>(windows);
        var services = builder.Services.BuildServiceProvider();
        var tray = new SparTray(builder.TrayOptions, builder.Actions, services, native);
        tray.Start();
        return (tray, native, windows, notes);
    }

    private static unsafe nint SessionBus()
    {
        nint error = 0;
        var bus = GLib.g_bus_get_sync(GLib.BusSession, 0, &error);
        Assert.True(bus != 0, "The window tests' private session has a bus.");
        return bus;
    }

    /// <summary>A method call as a panel makes it, from the test's thread; the main loop answers it. The reply is owned.</summary>
    private static unsafe nint Call(nint bus, string name, string path, string interfaceName, string method, string parameters)
    {
        nint error = 0;
        var arguments = GLib.g_variant_parse(0, parameters, 0, 0, &error);
        Assert.True(arguments != 0, $"'{parameters}' parses.");
        var reply = GLib.g_dbus_connection_call_sync(bus, name, path, interfaceName, method, arguments, 0, 0, 5_000, 0, &error);
        GLib.g_variant_unref(arguments);
        Assert.True(reply != 0, $"{interfaceName}.{method}: {GLib.ErrorMessage(error)}");
        return reply;
    }

    private static string Print(nint value)
    {
        var text = GLib.TakeString(GLib.g_variant_print(value, 1)) ?? "";
        GLib.g_variant_unref(value);
        return text;
    }

    private static bool HasOwner(nint bus, string name) =>
        Print(Call(bus, "org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "NameHasOwner", $"('{name}',)")) == "(true,)";

    private static async Task UntilAsync(Func<bool> done, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < deadline, $"Timed out waiting until {what}.");
            await Task.Delay(20, Token);
        }
    }

    /// <summary>A StatusNotifierWatcher of the test's own: it owns the watcher's name and records each registered item.</summary>
    private sealed unsafe class FakeWatcher : IDisposable
    {
        private readonly nint _bus;
        private readonly nint _node;
        private readonly uint _registration;
        private readonly uint _owner;
        private readonly GCHandle _self;
        private readonly List<string> _registered = [];

        public FakeWatcher(nint bus)
        {
            _bus = bus;
            _self = GCHandle.Alloc(this);
            nint error = 0;
            _node = GLib.g_dbus_node_info_new_for_xml(WatcherXml, &error);
            var vtable = new GLib.InterfaceVTable { MethodCall = &OnCall };
            var info = GLib.g_dbus_node_info_lookup_interface(_node, "org.kde.StatusNotifierWatcher");
            _registration = GLib.g_dbus_connection_register_object(bus, "/StatusNotifierWatcher", info, &vtable, GCHandle.ToIntPtr(_self), null, &error);
            Assert.True(_registration != 0, GLib.ErrorMessage(error));
            _owner = GLib.g_bus_own_name_on_connection(bus, "org.kde.StatusNotifierWatcher", GLib.OwnNameDoNotQueue, 0, 0, 0, 0);
        }

        public List<string> Registered
        {
            get
            {
                lock (_registered)
                {
                    return [.. _registered];
                }
            }
        }

        public void Dispose()
        {
            if (!_self.IsAllocated)
            {
                return;
            }

            GLib.g_bus_unown_name(_owner);
            _ = GLib.g_dbus_connection_unregister_object(_bus, _registration);
            GLib.g_dbus_node_info_unref(_node);

            // The registration may still have a call on the main loop: the handle stays for the process's life.
        }

        [UnmanagedCallersOnly]
        private static void OnCall(nint connection, nint sender, nint path, nint interfaceName, nint method, nint parameters, nint invocation, nint data)
        {
            var child = GLib.g_variant_get_child_value(parameters, 0);
            var service = Marshal.PtrToStringUTF8(GLib.g_variant_get_string(child, null)) ?? "";
            GLib.g_variant_unref(child);
            if (GCHandle.FromIntPtr(data).Target is FakeWatcher watcher)
            {
                lock (watcher._registered)
                {
                    watcher._registered.Add(service);
                }
            }

            GLib.g_dbus_method_invocation_return_value(invocation, 0);
        }
    }

    /// <summary>The app's windows as the tray's built-in actions see them: a click focuses the main window.</summary>
    private sealed class FakeWindows : IWindows, IAppWindow
    {
        private int _focused;

        public int Focused => Volatile.Read(ref _focused);

        public IAppWindow Main => this;

        public IReadOnlyList<IAppWindow> All => [this];

        public string Id => "main";

        public string Kind => "main";

        public bool IsOpen => true;

        public event EventHandler<IAppWindow>? Opened { add { } remove { } }

        public event EventHandler<IAppWindow>? Closed { add { } remove { } }

        public Task<Result<IAppWindow, WindowOpenError>> OpenAsync(string kind, string? parameters = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public void Focus() => Interlocked.Increment(ref _focused);

        public void Minimize() { }

        public void Maximize() { }

        public void Restore() { }

        public void SetSize(int width, int height) { }

        public void SetTitle(string title) { }

        public Task<bool> SetCaptureProtectionAsync(bool protect) => Task.FromResult(false);

        public Task<bool> CloseAsync() => Task.FromResult(false);

        public ITaskbar Taskbar { get; } = new Spar.AppWindows.WindowTaskbar("main", () => null);

        public IPrinting Printing { get; } = new Spar.Printing.WindowPrinting(() => null, () => null);
    }
}
