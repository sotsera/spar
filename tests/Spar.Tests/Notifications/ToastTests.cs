using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Xml.Linq;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Spar.Notifications;
using Spar.Windows.Interop;
using Spar.Windows.Notifications;

namespace Spar.Tests.Notifications;

/// <summary>
/// Windows' toasts without showing one (a shown toast leaves its sender in the user's settings for good; the Sandbox
/// lane shows them): the XML a notification becomes, escaped; the keys a bare executable writes, in a private hive loaded
/// from a file (<c>RegLoadAppKey</c>), never the user's own registry; and the activator called through its COM
/// interfaces in this process, never registered with COM.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ToastTests : IDisposable
{
    private const string AppId = "com.example.SqlTool";
    private const string Executable = @"C:\Tools\Sql Tool\SqlTool.exe";
    private const int KeyAllAccess = 0xF003F;

    private static readonly Guid Clsid = new("1d7fdc65-1e4f-5b2d-9ec0-c1f30cea7cd5");

    private readonly string _folder = Directory.CreateTempSubdirectory("spar-toast-").FullName;
    private RegistryKey? _hive;

    private RegistryKey Hive => _hive ??= Load();

    public void Dispose()
    {
        _hive?.Dispose();

        // The hive unloads once its last handle is closed, which can take a moment.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(_folder, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 50)
            {
                Thread.Sleep(20);
            }
        }
    }

    [Fact]
    public void A_notification_becomes_a_toast_whose_text_is_escaped_and_whose_clicks_carry_its_ids()
    {
        var notification = new Notification("Backup <done> & \"checked\"", "Rows: 12\nTables: 'all'")
        {
            Id = "backup-1",
            Buttons = [new("open", "Open <log>"), new("later", "Later & again")],
        };

        var toast = XElement.Parse(WindowsToasts.Xml(notification));

        Assert.Equal("id=backup-1", (string?)toast.Attribute("launch"));
        Assert.Equal(
            ["Backup <done> & \"checked\"", "Rows: 12\nTables: 'all'"],
            toast.Element("visual")!.Element("binding")!.Elements("text").Select(text => text.Value));
        Assert.Equal("ToastGeneric", (string?)toast.Element("visual")!.Element("binding")!.Attribute("template"));
        Assert.Equal(
            ["Open <log> -> id=backup-1&button=open", "Later & again -> id=backup-1&button=later"],
            toast.Element("actions")!.Elements("action").Select(action => $"{action.Attribute("content")!.Value} -> {action.Attribute("arguments")!.Value}"));
    }

    [Fact]
    public void A_notification_without_a_body_buttons_or_id_has_one_text_and_carries_nothing()
    {
        var toast = XElement.Parse(WindowsToasts.Xml(new Notification("Done")));

        Assert.Equal("", (string?)toast.Attribute("launch"));
        Assert.Single(toast.Element("visual")!.Element("binding")!.Elements("text"));
        Assert.Null(toast.Element("actions"));
    }

    [Fact]
    public void The_keys_name_the_app_its_icon_and_the_activator_that_starts_the_executable()
    {
        var keys = Keys();

        Assert.True(keys.Write(Executable, "SQL Tool", @"C:\Data\notification-icon.png"));

        var app = $@"Software\Classes\AppUserModelId\{AppId}";
        Assert.Equal("SQL Tool", Value(app, "DisplayName"));
        Assert.Equal(@"C:\Data\notification-icon.png", Value(app, "IconUri"));
        Assert.Equal("{1d7fdc65-1e4f-5b2d-9ec0-c1f30cea7cd5}", Value(app, "CustomActivator"));
        Assert.Equal($"\"{Executable}\" -ToastActivated", Value(@"Software\Classes\CLSID\{1d7fdc65-1e4f-5b2d-9ec0-c1f30cea7cd5}\LocalServer32", ""));
    }

    [Fact]
    public void Keys_are_written_again_only_when_something_changed_and_removal_empties_the_hive()
    {
        var keys = Keys();
        Assert.True(keys.Write(Executable, "SQL Tool", iconPath: null));
        Assert.False(keys.Write(Executable, "SQL Tool", iconPath: null));

        Assert.True(keys.Write(@"D:\Moved\SqlTool.exe", "SQL Tool", iconPath: null));
        Assert.Equal("\"D:\\Moved\\SqlTool.exe\" -ToastActivated", Value(@"Software\Classes\CLSID\{1d7fdc65-1e4f-5b2d-9ec0-c1f30cea7cd5}\LocalServer32", ""));
        Assert.True(keys.Write(@"D:\Moved\SqlTool.exe", "SQL Tool", @"C:\Data\icon.png"));
        Assert.True(keys.Write(@"D:\Moved\SqlTool.exe", "SQL Tool", iconPath: null));
        Assert.Null(Value($@"Software\Classes\AppUserModelId\{AppId}", "IconUri"));

        Assert.True(keys.Remove());
        Assert.False(keys.Remove());
        using var classes = Hive.OpenSubKey(@"Software\Classes")!;
        Assert.Equal(["AppUserModelId", "CLSID"], classes.GetSubKeyNames().Order());
        using var ids = classes.OpenSubKey("AppUserModelId")!;
        using var clsids = classes.OpenSubKey("CLSID")!;
        Assert.Empty(ids.GetSubKeyNames());
        Assert.Empty(clsids.GetSubKeyNames());
    }

    [Fact]
    public void The_activator_hands_on_spar_s_clicks_for_its_own_app_and_drops_the_rest()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "COM.");
        var clicks = new List<string>();
        var dropped = new List<string>();
        var activator = new ToastActivator(
            AppId,
            startedByClick: true,
            click => clicks.Add($"{click.Id}/{click.Button} first={click.IsFirstLaunch}"),
            dropped.Add);

        var callback = Callback(activator);
        try
        {
            Assert.Equal(0, callback.Activate(AppId, "id=backup", 0, 0));
            Assert.Equal(0, callback.Activate(AppId.ToUpperInvariant(), "id=backup&button=open", 0, 0));
            Assert.Equal(0, callback.Activate("com.example.Other", "id=backup", 0, 0));
            Assert.Equal(0, callback.Activate(AppId, "--spar-link sqltool:x", 0, 0));
            Assert.Equal(0, callback.Activate(AppId, null, 0, 0));
        }
        finally
        {
            Com.Release(callback);
        }

        Assert.Equal(["backup/ first=True", "backup/open first=False"], clicks);
        Assert.Equal(
            ["it was for another app id", "its arguments are not ones Spar's toasts carry", "its arguments are not ones Spar's toasts carry"],
            dropped);
    }

    [Fact]
    public void A_handler_that_throws_never_reaches_com()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "COM.");
        var dropped = new List<string>();
        var activator = new ToastActivator(AppId, startedByClick: false, _ => throw new InvalidOperationException("bad"), dropped.Add);

        var callback = Callback(activator);
        try
        {
            Assert.Equal(0, callback.Activate(AppId, "id=a", 0, 0));
        }
        finally
        {
            Com.Release(callback);
        }

        Assert.Equal(["InvalidOperationException: bad"], dropped);
    }

    [Fact]
    public void The_class_factory_refuses_aggregation_and_unknown_interfaces()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "COM.");
        var activator = new ToastActivator(AppId, startedByClick: false, _ => { }, _ => { });
        var unknown = Com.Expose(activator);
        try
        {
            var factory = Com.Borrow<IClassFactory>(unknown);
            try
            {
                Assert.Equal(Toasts.NoAggregation, Create(factory, outer: unknown, Toasts.IidActivationCallback, out _));
                Assert.Equal(Toasts.NoInterface, Create(factory, outer: 0, Toasts.IidXmlDocument, out _));
                Assert.Equal(0, Create(factory, outer: 0, Toasts.IidActivationCallback, out var callback));
                Assert.NotEqual(0, callback);
                Marshal.Release(callback);
            }
            finally
            {
                Com.Release(factory);
            }
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    private static int Create(IClassFactory factory, nint outer, Guid iid, out nint instance) =>
        factory.CreateInstance(outer, iid, out instance);

    /// <summary>The activator's callback through its COM vtable, as the notification platform calls it.</summary>
    private static INotificationActivationCallback Callback(ToastActivator activator)
    {
        var unknown = Com.Expose(activator);
        try
        {
            return Com.Borrow<INotificationActivationCallback>(unknown);
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    private ToastRegistration Keys()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The Windows registry.");
        return new ToastRegistration(AppId, Clsid, Hive);
    }

    private object? Value(string key, string name)
    {
        using var opened = Hive.OpenSubKey(key);
        return opened?.GetValue(name);
    }

    private RegistryKey Load()
    {
        var status = RegLoadAppKeyW(Path.Combine(_folder, "user.dat"), out var handle, KeyAllAccess, 0, 0);
        Assert.True(status == 0, $"RegLoadAppKey failed with {status}.");
        return RegistryKey.FromHandle(handle);
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegLoadAppKeyW(string file, out SafeRegistryHandle key, int access, int options, int reserved);
}
