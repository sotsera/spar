using System.Runtime.Versioning;
using Spar.Linux.Registration;
using Spar.Registration;

namespace Spar.Tests.Registration;

/// <summary>
/// The bare executable's registration on Linux (<c>docs/app-model.md</c> 3.25), in folders of the test's own: the user's
/// desktop file starts the executable with <c>--spar-open %U</c> and lists the schemes and types, the MIME types Spar
/// defines get a shared-mime-info file, both databases are updated, and removal takes both; the user's own desktop file
/// is never touched; a Flatpak or a system package's desktop file is an installer. The app's icon goes into the user's
/// hicolor theme, named by the desktop file, and removal takes it; an app without one gets no <c>Icon</c> key.
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class XdgRegistrationStoreTests : IDisposable
{
    private const string AppId = "com.example.SqlTool";

    private static readonly byte[] IconPng = [0x89, (byte)'P', (byte)'N', (byte)'G', 1, 2, 3];

    private readonly string _folder = Directory.CreateTempSubdirectory("spar-xdg-").FullName;
    private readonly List<string> _tools = [];

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string DataHome => Path.Combine(_folder, "home", ".local", "share");

    private string SystemData => Path.Combine(_folder, "usr", "share");

    [Fact]
    public void Writes_the_desktop_file_and_the_mime_types_then_updates_both_databases()
    {
        var store = Store();

        store.Write(Plan("/opt/sql tool/SqlTool"));

        Assert.Equal(
            "[Desktop Entry]\n" +
            "Type=Application\n" +
            "Name=SQL Tool\n" +
            "Exec=\"/opt/sql tool/SqlTool\" --spar-open %U\n" +
            "Icon=com.example.SqlTool\n" +
            "Terminal=false\n" +
            "StartupWMClass=com.example.SqlTool\n" +
            "MimeType=x-scheme-handler/sqltool;application/x-com.example.sqltool-sqlrecipe;application/sql;\n" +
            $"X-Spar-Registration={Plan("/opt/sql tool/SqlTool").Fingerprint}\n",
            File.ReadAllText(store.DesktopFile));
        Assert.Equal(
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
            "<mime-info xmlns=\"http://www.freedesktop.org/standards/shared-mime-info\">\n" +
            "  <mime-type type=\"application/x-com.example.sqltool-sqlrecipe\">\n" +
            "    <comment>SQL Server recipe &amp; notes</comment>\n" +
            "    <glob pattern=\"*.sqlrecipe\" />\n" +
            "  </mime-type>\n" +
            "</mime-info>\n",
            File.ReadAllText(store.MimeFile));
        Assert.Equal(IconPng, File.ReadAllBytes(Path.Combine(DataHome, "icons", "hicolor", "256x256", "apps", AppId + ".png")));
        Assert.Equal(Plan("/opt/sql tool/SqlTool").Fingerprint, store.ReadFingerprint());
        Assert.Equal(
            [$"update-desktop-database {Path.Combine(DataHome, "applications")}", $"update-mime-database {Path.Combine(DataHome, "mime")}"],
            _tools);
    }

    [Fact]
    public void Removal_takes_both_files_and_a_second_removal_finds_nothing()
    {
        var store = Store();
        store.Write(Plan("/opt/SqlTool/SqlTool"));
        _tools.Clear();

        Assert.True(store.Remove());

        Assert.False(File.Exists(store.DesktopFile));
        Assert.False(File.Exists(store.MimeFile));
        Assert.False(File.Exists(store.IconFile));
        Assert.Equal(2, _tools.Count);
        Assert.False(store.Remove());
        Assert.Null(store.ReadFingerprint());
    }

    [Fact]
    public void An_app_without_an_icon_gets_no_icon_key_and_no_icon_file()
    {
        var store = Store(icon: false);

        store.Write(Plan("/opt/SqlTool/SqlTool"));

        Assert.DoesNotContain("Icon=", File.ReadAllText(store.DesktopFile), StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(DataHome, "icons")));
        Assert.True(store.Remove());
    }

    [Fact]
    public void The_users_own_desktop_file_is_never_rewritten_or_removed()
    {
        var store = Store();
        Directory.CreateDirectory(Path.GetDirectoryName(store.DesktopFile)!);
        File.WriteAllText(store.DesktopFile, "[Desktop Entry]\nName=Mine\n");

        Assert.Null(store.ReadFingerprint());
        Assert.False(store.Remove());
        Assert.Throws<IOException>(() => store.Write(Plan("/opt/SqlTool/SqlTool")));
        Assert.Equal("[Desktop Entry]\nName=Mine\n", File.ReadAllText(store.DesktopFile));
    }

    [Fact]
    public void A_flatpak_or_a_system_packages_desktop_file_is_an_installer()
    {
        Assert.Null(Store().Installer);
        Assert.Equal("Flatpak", Store(inFlatpak: true).Installer);

        var packaged = Path.Combine(SystemData, "applications", AppId + ".desktop");
        Directory.CreateDirectory(Path.GetDirectoryName(packaged)!);
        File.WriteAllText(packaged, "[Desktop Entry]\n");

        Assert.Equal("system package", Store().Installer);
    }

    private XdgRegistrationStore Store(bool inFlatpak = false, bool icon = true)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The Linux host's store.");
        var png = icon ? IconPng : ReadOnlyMemory<byte>.Empty;
        return new XdgRegistrationStore(AppId, DataHome, [SystemData], inFlatpak, png, (tool, arguments) =>
        {
            _tools.Add(tool + " " + string.Join(' ', arguments));
            return true;
        });
    }

    private static RegistrationPlan Plan(string executable)
    {
        var setup = new RegistrationSetup(
            new RegistrationOptions().OnFirstStart().InstalledAppsEntry(),
            AppId,
            "SQL Tool",
            null,
            "1.2.0",
            ["sqltool"],
            [
                new FileTypeDeclaration(".sqlrecipe", "SQL Server recipe & notes", IsDefault: true, MimeType: null),
                new FileTypeDeclaration(".sql", "SQL script", IsDefault: false, MimeType: "application/sql"),
            ]);
        return setup.Plan(executable);
    }
}
