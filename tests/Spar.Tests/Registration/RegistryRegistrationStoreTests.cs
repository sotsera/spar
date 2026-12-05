using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Spar.Registration;
using Spar.Windows.Registration;

namespace Spar.Tests.Registration;

/// <summary>
/// The bare executable's registration on Windows (<c>docs/app-model.md</c> 3.25), written into a private registry hive
/// loaded from a file (<c>RegLoadAppKey</c>), never the user's own registry: the scheme and the file type's ProgID start
/// the executable with Spar's arguments, as the MSI's do; the installed apps entry runs <c>--spar-unregister</c>; removal
/// takes exactly what was written, leaves a default another program took since, and empties the hive again; an MSI's
/// marker makes the app <c>Installed</c>.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class RegistryRegistrationStoreTests : IDisposable
{
    private const string AppId = "com.example.SqlTool";
    private const string Executable = @"C:\Tools\Sql Tool\SqlTool.exe";
    private const int KeyAllAccess = 0xF003F;

    private readonly string _folder = Directory.CreateTempSubdirectory("spar-hive-").FullName;
    private RegistryKey? _hive;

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
    public void Writes_the_scheme_the_file_types_and_the_installed_apps_entry_as_the_msi_does()
    {
        var store = Store();

        store.Write(Plan(entry: true));

        Assert.Equal(Plan(entry: true).Fingerprint, store.ReadFingerprint());
        Assert.Equal("URL:SQL Tool", Value(@"Software\Classes\sqltool", ""));
        Assert.Equal("", Value(@"Software\Classes\sqltool", "URL Protocol"));
        Assert.Equal($"\"{Executable}\" --spar-link \"%1\"", Value(@"Software\Classes\sqltool\shell\open\command", ""));
        Assert.Equal("", Value(@"Software\Classes\.sqlrecipe\OpenWithProgids", "com.example.SqlTool.sqlrecipe"));
        Assert.Equal("com.example.SqlTool.sqlrecipe", Value(@"Software\Classes\.sqlrecipe", ""));
        Assert.Null(Value(@"Software\Classes\.sql", ""));
        Assert.Equal("SQL Server recipe", Value(@"Software\Classes\com.example.SqlTool.sqlrecipe", ""));
        Assert.Equal(AppId, Value(@"Software\Classes\com.example.SqlTool.sqlrecipe", "AppUserModelID"));
        Assert.Equal("Document", Value(@"Software\Classes\com.example.SqlTool.sqlrecipe\shell\open", "MultiSelectModel"));
        Assert.Equal($"\"{Executable}\" --spar-file \"%1\"", Value(@"Software\Classes\com.example.SqlTool.sql\shell\open\command", ""));

        var entry = $@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{AppId}";
        Assert.Equal("SQL Tool", Value(entry, "DisplayName"));
        Assert.Equal("1.2.0", Value(entry, "DisplayVersion"));
        Assert.Equal("Example Ltd", Value(entry, "Publisher"));
        Assert.Equal(Executable + ",0", Value(entry, "DisplayIcon"));
        Assert.Equal(1, Value(entry, "NoModify"));
        Assert.Equal($"\"{Executable}\" --spar-unregister", Value(entry, "UninstallString"));
        Assert.Equal($"\"{Executable}\" --spar-unregister", Value(entry, "QuietUninstallString"));
    }

    [Fact]
    public void Removal_takes_what_was_written_and_leaves_the_hive_as_it_was()
    {
        var store = Store();
        Set(@"Software\Classes\.txt\OpenWithProgids", "txtfile", "");
        store.Write(Plan(entry: true));

        Assert.True(store.Remove());

        Assert.Null(store.ReadFingerprint());
        Assert.False(store.Remove());
        Assert.Equal(
            ["Classes", @"Classes\.txt", @"Classes\.txt\OpenWithProgids", "Microsoft", @"Microsoft\Windows", @"Microsoft\Windows\CurrentVersion", @"Microsoft\Windows\CurrentVersion\Uninstall"],
            Keys("Software"));
    }

    [Fact]
    public void A_default_another_program_took_since_stays_and_a_rewrite_replaces_the_old_registration()
    {
        var store = Store();
        store.Write(Plan(entry: true));
        Set(@"Software\Classes\.sqlrecipe", "", "Other.Recipe");

        // Moved, and without the entry: the old entry goes with the old registration.
        store.Write(Plan(entry: false, executable: @"D:\Portable\SqlTool.exe"));

        Assert.Equal("Other.Recipe", Value(@"Software\Classes\.sqlrecipe", ""));
        Assert.Null(Hive.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{AppId}"));
        Assert.Equal("\"D:\\Portable\\SqlTool.exe\" --spar-link \"%1\"", Value(@"Software\Classes\sqltool\shell\open\command", ""));

        store.Remove();
        Assert.Equal("Other.Recipe", Value(@"Software\Classes\.sqlrecipe", ""));
    }

    [Fact]
    public void An_msis_marker_or_package_identity_is_an_installer()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The Windows registry.");
        Assert.Null(Store().Installer);
        Assert.Equal("MSIX package", new RegistryRegistrationStore(AppId, Hive, null, packaged: true).Installer);

        Set($@"Software\Spar\{AppId}", "Installer", "msi");

        Assert.Equal("MSI", Store().Installer);
    }

    [Fact]
    public void A_process_without_package_identity_has_no_packaged_app_user_model_id()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The Windows app model.");

        // The packaged case, PackageFamilyName!App, runs in Windows Sandbox: the Notebook's MSIX shows its toasts.
        Assert.False(RegistryRegistrationStore.HasPackageIdentity());
        Assert.Null(RegistryRegistrationStore.PackagedAppUserModelId());
    }

    private RegistryKey Hive => _hive ??= Load();

    private RegistryRegistrationStore Store()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The Windows registry.");
        return new RegistryRegistrationStore(AppId, Hive, machine: null);
    }

    private static RegistrationPlan Plan(bool entry, string executable = Executable)
    {
        var options = new RegistrationOptions().OnFirstStart();
        if (entry)
        {
            options.InstalledAppsEntry();
        }

        var setup = new RegistrationSetup(
            options,
            AppId,
            "SQL Tool",
            "Example Ltd",
            "1.2.0",
            ["sqltool"],
            [
                new FileTypeDeclaration(".sqlrecipe", "SQL Server recipe", IsDefault: true, MimeType: null),
                new FileTypeDeclaration(".sql", "SQL script", IsDefault: false, MimeType: "application/sql"),
            ]);
        return setup.Plan(executable);
    }

    private void Set(string key, string name, string value)
    {
        using var created = Hive.CreateSubKey(key);
        created.SetValue(name, value);
    }

    private object? Value(string key, string name)
    {
        using var opened = Hive.OpenSubKey(key);
        return opened?.GetValue(name);
    }

    /// <summary>Every key under <paramref name="path"/>, sorted.</summary>
    private List<string> Keys(string path)
    {
        var keys = new List<string>();
        using var key = Hive.OpenSubKey(path)!;
        foreach (var name in key.GetSubKeyNames())
        {
            var child = path + "\\" + name;
            keys.Add(child[(path.Length + 1)..]);
            keys.AddRange(Keys(child).Select(grandchild => name + "\\" + grandchild));
        }

        return [.. keys.Order(StringComparer.Ordinal)];
    }

    /// <summary>A hive of this test's own, in a file under its folder, which no other process sees.</summary>
    private RegistryKey Load()
    {
        var status = RegLoadAppKeyW(Path.Combine(_folder, "user.dat"), out var handle, KeyAllAccess, 0, 0);
        Assert.True(status == 0, $"RegLoadAppKey failed with {status}.");
        return RegistryKey.FromHandle(handle);
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegLoadAppKeyW(string file, out SafeRegistryHandle key, int access, int options, int reserved);
}
