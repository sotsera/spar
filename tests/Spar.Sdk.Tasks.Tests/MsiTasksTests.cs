using System.Xml.Linq;
using Spar.Sdk.Tasks.Packages;

namespace Spar.Sdk.Tasks.Tests;

/// <summary>
/// The app's MSI (decisions "M4a's decide-first questions", item 5, "The MSI needs the app's own WiX" and "The MSI
/// installs per user by default"): the product version, the upgrade code and the install folder's name, and the WiX
/// source and project SparMsiSource writes, with its checks of the facts (SPAR146). WiX itself builds them in
/// <c>Spar.PackageTests</c>, from a new app's own reference.
/// </summary>
public sealed class MsiTasksTests : IDisposable
{
    private static readonly XNamespace Wix = "http://wixtoolset.org/schemas/v4/wxs";

    // A space and non-ASCII letters, as a user's documents folder can have.
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("spar-msi Äpp-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Theory]
    [InlineData("1.4.0", "1.4.0")]
    [InlineData("1.4.0.0", "1.4.0")]
    [InlineData("1.4.0.7", "1.4.0")]
    [InlineData("2", "2.0.0")]
    [InlineData(" 01.2 ", "1.2.0")]
    [InlineData("255.255.65535.65535", "255.255.65535")]
    public void The_product_version_is_the_first_three_numbers_of_FileVersion(string fileVersion, string version) =>
        Assert.Equal(version, MsiSource.ProductVersion(fileVersion));

    [Theory]
    [InlineData("")]
    [InlineData("256.0.0")]
    [InlineData("1.256.0")]
    [InlineData("1.0.65536")]
    [InlineData("1.0.0.65536")]
    [InlineData("1.2.3.4.5")]
    [InlineData("1.2.0-beta")]
    [InlineData("1..2")]
    public void A_FileVersion_Windows_Installer_cannot_take_has_no_product_version(string fileVersion) =>
        Assert.Null(MsiSource.ProductVersion(fileVersion));

    [Fact]
    public void The_upgrade_code_is_a_name_based_GUID_of_the_app_id_that_never_changes()
    {
        var code = MsiSource.UpgradeCode("com.example.tests.WindowHost");

        // Every version an app ever shipped carries this code: changing how it is made would orphan installed copies.
        Assert.Equal(new Guid("43e66512-c5f1-55de-9685-408b7c76cc6f"), code);
        Assert.Equal(5, code.Version);
        Assert.Equal(code, MsiSource.UpgradeCode("com.example.tests.WindowHost"));
        Assert.NotEqual(code, MsiSource.UpgradeCode("com.example.tests.WindowHosts"));
    }

    [Theory]
    [InlineData("Notes", true)]
    [InlineData("Contoso Notes 2", true)]
    [InlineData("Notes.app", true)]
    [InlineData("Ünïcode Nötes", true)]
    [InlineData("", false)]
    [InlineData("Notes.", false)]
    [InlineData("Notes ", false)]
    [InlineData("A/B", false)]
    [InlineData("What?", false)]
    [InlineData("con", false)]
    [InlineData("LPT1.txt", false)]
    public void The_install_folder_is_named_after_the_app_when_Windows_takes_the_name(string name, bool valid) =>
        Assert.Equal(valid, MsiSource.IsFolderName(name));

    [Fact]
    public void The_source_is_a_dual_purpose_package_of_the_published_files_with_a_Start_menu_shortcut()
    {
        var publish = Publication();
        var task = Source(publish, Folder("staging"));

        var (succeeded, engine) = Run(task);

        Assert.True(succeeded, string.Join("\n", engine.Errors.Select(e => e.Message)));
        var package = Read(Path.Combine(task.StagingDirectory, MsiSource.SourceFile)).Root!.Element(Wix + "Package")!;
        Assert.Equal("Contoso Notes", (string?)package.Attribute("Name"));
        Assert.Equal("Contoso", (string?)package.Attribute("Manufacturer"));
        Assert.Equal("2.5.1", (string?)package.Attribute("Version"));
        Assert.Equal("perUserOrMachine", (string?)package.Attribute("Scope"));
        Assert.Equal(MsiSource.UpgradeCode("com.example.Notes").ToString("D").ToUpperInvariant(), (string?)package.Attribute("UpgradeCode"));

        var upgrade = package.Element(Wix + "MajorUpgrade")!;
        Assert.Equal("yes", (string?)upgrade.Attribute("AllowSameVersionUpgrades"));
        Assert.Contains("newer version", (string?)upgrade.Attribute("DowngradeErrorMessage"), StringComparison.Ordinal);

        var install = package.Descendants(Wix + "Directory").Single(d => (string?)d.Attribute("Id") == "INSTALLFOLDER");
        Assert.Equal("ProgramFiles64Folder", (string?)install.Parent!.Attribute("Id"));
        Assert.Equal("Contoso Notes", (string?)install.Attribute("Name"));
        Assert.Equal(["runtimes", "win-x64"], install.Descendants(Wix + "Directory").Select(d => (string)d.Attribute("Name")!));

        var sources = package.Descendants(Wix + "File").Select(f => Path.GetRelativePath(publish, (string)f.Attribute("Source")!)).ToArray();
        Assert.Equal(["Notes.exe", Path.Combine("runtimes", "win-x64", "native.dll"), "settings.json"], sources);
        Assert.All(package.Descendants(Wix + "File"), file => Assert.Equal("yes", (string?)file.Attribute("KeyPath")));

        var shortcut = package.Descendants(Wix + "Shortcut").Single();
        Assert.Equal("ProgramMenuFolder", (string?)shortcut.Parent!.Attribute("Directory"));
        Assert.Equal("[INSTALLFOLDER]Notes.exe", (string?)shortcut.Attribute("Target"));
        Assert.Equal("com.example.Notes", (string?)shortcut.Element(Wix + "ShortcutProperty")!.Attribute("Value"));
        var key = shortcut.Parent!.Element(Wix + "RegistryValue")!;
        Assert.Equal(("HKMU", @"Software\Spar\com.example.Notes", "msi", "yes"),
            ((string?)key.Attribute("Root"), (string?)key.Attribute("Key"), (string?)key.Attribute("Value"), (string?)key.Attribute("KeyPath")));

        Assert.Equal("Notes, kept", Property(package, "ARPCOMMENTS"));
        Assert.Equal("AppIcon.ico", Property(package, "ARPPRODUCTICON"));
        Assert.Equal(task.IconFile, (string?)package.Element(Wix + "Icon")!.Attribute("SourceFile"));
    }

    [Fact]
    public void The_schemes_and_file_types_are_keys_under_HKMU_that_start_the_app_with_Spar_s_arguments()
    {
        var task = Source(Publication(), Folder("staging"));
        task.RegistrationFile = RegistrationFileTests.WriteDeclared(Folder("obj"));

        var (succeeded, engine) = Run(task);

        Assert.True(succeeded, string.Join("\n", engine.Errors.Select(e => e.Message)));
        var package = Read(Path.Combine(task.StagingDirectory, MsiSource.SourceFile)).Root!.Element(Wix + "Package")!;
        var component = package.Descendants(Wix + "Component").Single(c => (string?)c.Attribute("Id") == "Registration");
        var values = component.Elements(Wix + "RegistryValue")
            .Select(v => string.Join('|', (string?)v.Attribute("Root"), (string?)v.Attribute("Key"), (string?)v.Attribute("Name"), (string?)v.Attribute("Value")))
            .ToList();
        const string Exe = "\"[#AppExecutable]\"";
        const string OpenLink = Exe + " --spar-link \"%1\"";
        const string OpenFile = Exe + " --spar-file \"%1\"";
        string[] expected =
        [
            @"HKMU|Software\Spar\com.example.Notes|Registration|1",
            @"HKMU|Software\Classes\sqltool||URL:Contoso Notes",
            @"HKMU|Software\Classes\sqltool|URL Protocol|",
            @"HKMU|Software\Classes\sqltool\DefaultIcon||" + Exe + ",0",
            @"HKMU|Software\Classes\sqltool\shell\open\command||" + OpenLink,
            @"HKMU|Software\Classes\sqltool-beta||URL:Contoso Notes",
            @"HKMU|Software\Classes\sqltool-beta|URL Protocol|",
            @"HKMU|Software\Classes\sqltool-beta\DefaultIcon||" + Exe + ",0",
            @"HKMU|Software\Classes\sqltool-beta\shell\open\command||" + OpenLink,
            @"HKMU|Software\Classes\.sqlrecipe\OpenWithProgids|com.example.Notes.sqlrecipe|",
            @"HKMU|Software\Classes\.sqlrecipe||com.example.Notes.sqlrecipe",
            @"HKMU|Software\Classes\com.example.Notes.sqlrecipe||SQL Server [\[]recipe[\]]",
            @"HKMU|Software\Classes\com.example.Notes.sqlrecipe|AppUserModelID|com.example.Notes",
            @"HKMU|Software\Classes\com.example.Notes.sqlrecipe\DefaultIcon||" + Exe + ",0",
            @"HKMU|Software\Classes\com.example.Notes.sqlrecipe\shell\open|MultiSelectModel|Document",
            @"HKMU|Software\Classes\com.example.Notes.sqlrecipe\shell\open\command||" + OpenFile,
            @"HKMU|Software\Classes\.sql\OpenWithProgids|com.example.Notes.sql|",
            @"HKMU|Software\Classes\com.example.Notes.sql||SQL script",
            @"HKMU|Software\Classes\com.example.Notes.sql|AppUserModelID|com.example.Notes",
            @"HKMU|Software\Classes\com.example.Notes.sql\DefaultIcon||" + Exe + ",0",
            @"HKMU|Software\Classes\com.example.Notes.sql\shell\open|MultiSelectModel|Document",
            @"HKMU|Software\Classes\com.example.Notes.sql\shell\open\command||" + OpenFile,
        ];
        Assert.Equal(expected, values);
        Assert.Equal("yes", (string?)component.Elements(Wix + "RegistryValue").First().Attribute("KeyPath"));
        Assert.Equal("AppExecutable", (string?)package.Descendants(Wix + "File").Single(f => ((string)f.Attribute("Source")!).EndsWith("Notes.exe", StringComparison.Ordinal)).Attribute("Id"));
    }

    [Fact]
    public void Notifications_register_the_app_s_name_icon_and_toast_activator_as_the_spike_s_msi_did()
    {
        var task = Source(Publication(), Folder("staging"));
        var icon = Spar.Sdk.Tasks.Icons.IconFile.Make(new Spar.Sdk.Tasks.Icons.RgbaImage(256, 256, new byte[256 * 256 * 4]));
        File.WriteAllBytes(task.IconFile, icon);
        task.RegistrationFile = Path.Combine(Folder("obj"), "spar-registration.txt");
        File.WriteAllText(task.RegistrationFile, "notifications\n");

        var (succeeded, engine) = Run(task);

        Assert.True(succeeded, string.Join("\n", engine.Errors.Select(e => e.Message)));
        var package = Read(Path.Combine(task.StagingDirectory, MsiSource.SourceFile)).Root!.Element(Wix + "Package")!;
        // The app id's CLSID (ToastActivatorId), which every package and the running app name.
        const string clsid = "{9FB07829-591E-55C7-8655-01C8291CBA40}";
        var values = package.Descendants(Wix + "Component").Single(c => (string?)c.Attribute("Id") == "Registration").Elements(Wix + "RegistryValue")
            .Select(v => string.Join('|', (string?)v.Attribute("Root"), (string?)v.Attribute("Key"), (string?)v.Attribute("Name"), (string?)v.Attribute("Value")));
        Assert.Equal(
            [
                @"HKMU|Software\Spar\com.example.Notes|Registration|1",
                @"HKMU|Software\Classes\AppUserModelId\com.example.Notes|DisplayName|Contoso Notes",
                @"HKMU|Software\Classes\AppUserModelId\com.example.Notes|CustomActivator|" + clsid,
                @"HKMU|Software\Classes\AppUserModelId\com.example.Notes|IconUri|[#NotificationIcon]",
                $@"HKMU|Software\Classes\CLSID\{clsid}\LocalServer32||""[#AppExecutable]"" -ToastActivated",
            ],
            values);

        var properties = package.Descendants(Wix + "ShortcutProperty").Select(p => $"{(string?)p.Attribute("Key")}={(string?)p.Attribute("Value")}");
        Assert.Equal(["System.AppUserModel.ID=com.example.Notes", "System.AppUserModel.ToastActivatorCLSID=" + clsid], properties);

        var file = package.Descendants(Wix + "File").Single(f => (string?)f.Attribute("Id") == "NotificationIcon");
        Assert.Equal(MsiSource.NotificationIconFile, (string?)file.Attribute("Name"));
        Assert.Equal(Spar.Sdk.Tasks.Icons.IconFile.LargestPng(icon), File.ReadAllBytes((string)file.Attribute("Source")!));
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], File.ReadAllBytes((string)file.Attribute("Source")!)[..4]);
    }

    [Fact]
    public void Notifications_without_a_PNG_in_the_icon_have_no_icon_and_without_notifications_no_activator()
    {
        var task = Source(Publication(), Folder("staging"));
        task.RegistrationFile = Path.Combine(Folder("obj"), "spar-registration.txt");
        File.WriteAllText(task.RegistrationFile, "notifications\n");

        var (succeeded, _) = Run(task);

        Assert.True(succeeded);
        var package = Read(Path.Combine(task.StagingDirectory, MsiSource.SourceFile)).Root!.Element(Wix + "Package")!;
        Assert.DoesNotContain(package.Descendants(Wix + "RegistryValue"), v => (string?)v.Attribute("Name") == "IconUri");
        Assert.DoesNotContain(package.Descendants(Wix + "File"), f => (string?)f.Attribute("Id") == "NotificationIcon");
        Assert.Contains(package.Descendants(Wix + "RegistryValue"), v => (string?)v.Attribute("Name") == "CustomActivator");

        var declared = Source(Publication(), Folder("staging-links"));
        declared.RegistrationFile = RegistrationFileTests.WriteDeclared(Folder("obj-links"));
        Assert.True(Run(declared).Succeeded);
        var links = Read(Path.Combine(declared.StagingDirectory, MsiSource.SourceFile)).Root!;
        Assert.DoesNotContain(links.Descendants(Wix + "RegistryValue"), v => ((string?)v.Attribute("Key"))!.Contains("AppUserModelId", StringComparison.Ordinal));
        Assert.Single(links.Descendants(Wix + "ShortcutProperty"));
    }

    [Fact]
    public void Without_schemes_or_file_types_the_package_registers_nothing()
    {
        var task = Source(Publication(), Folder("staging"));
        var empty = Path.Combine(Folder("obj"), "spar-registration.txt");
        File.WriteAllText(empty, "");
        task.RegistrationFile = empty;

        var (succeeded, _) = Run(task);

        Assert.True(succeeded);
        var package = Read(Path.Combine(task.StagingDirectory, MsiSource.SourceFile)).Root!;
        Assert.DoesNotContain(package.Descendants(Wix + "Component"), c => (string?)c.Attribute("Id") == "Registration");
    }
    [Fact]
    public void Without_a_description_or_an_icon_the_package_names_neither()
    {
        var task = Source(Publication(), Folder("staging"));
        task.Description = " ";
        task.IconFile = "";

        var (succeeded, _) = Run(task);

        Assert.True(succeeded);
        var package = Read(Path.Combine(task.StagingDirectory, MsiSource.SourceFile)).Root!.Element(Wix + "Package")!;
        Assert.Null(package.Element(Wix + "SummaryInformation"));
        Assert.Null(package.Element(Wix + "Icon"));
        Assert.Empty(package.Elements(Wix + "Property"));
        Assert.Null(package.Descendants(Wix + "Shortcut").Single().Attribute("Description"));
    }

    [Fact]
    public void WiX_reads_the_facts_literally()
    {
        var task = Source(Publication(), Folder("staging"));
        task.Company = "Contoso $(Evil) & <Sons>";

        var (succeeded, _) = Run(task);

        Assert.True(succeeded);
        var package = Read(Path.Combine(task.StagingDirectory, MsiSource.SourceFile)).Root!.Element(Wix + "Package")!;
        Assert.Equal("Contoso $$(Evil) & <Sons>", (string?)package.Attribute("Manufacturer"));
    }

    [Fact]
    public void The_project_imports_WiX_from_the_app_s_reference_and_none_of_the_app_s_build_files()
    {
        var wixSdk = Folder("nuget $(x);@100%");
        var task = Source(Publication(), Folder("staging"));
        task.WixSdk = wixSdk;

        var (succeeded, _) = Run(task);

        Assert.True(succeeded);
        Assert.Equal(Path.Combine(task.StagingDirectory, MsiSource.ProjectFile), task.Project);
        Assert.Equal(Path.Combine(task.StagingDirectory, "bin", "Notes-2.5.1-x64.msi"), task.Package);

        var project = Read(task.Project).Root!;
        string? Value(string name) => project.Descendants(name).SingleOrDefault()?.Value;
        Assert.Equal("false", Value("ImportDirectoryBuildProps"));
        Assert.Equal("false", Value("ImportDirectoryBuildTargets"));
        Assert.Equal("false", Value("ImportDirectoryPackagesProps"));
        Assert.Equal("Package", Value("OutputType"));
        Assert.Equal("Notes-2.5.1-x64", Value("OutputName"));
        Assert.Equal("x64", Value("InstallerPlatform"));
        Assert.Equal("ICE57;ICE61", Value("SuppressIces"));
        Assert.Equal(MsiSource.SourceFile, (string?)project.Descendants("Compile").Single().Attribute("Include"));

        var escaped = wixSdk.Replace("%", "%25").Replace("$", "%24").Replace("(", "%28").Replace(")", "%29").Replace(";", "%3B").Replace("@", "%40");
        Assert.Equal(
            [Path.Combine(escaped, "Sdk", "Sdk.props"), Path.Combine(escaped, "Sdk", "Sdk.targets")],
            project.Elements("Import").Select(i => (string)i.Attribute("Project")!));
    }

    [Fact]
    public void An_unchanged_package_leaves_the_source_and_the_project_as_they_were()
    {
        var publish = Publication();
        var staging = Folder("staging");
        Assert.True(Run(Source(publish, staging)).Succeeded);
        var source = Path.Combine(staging, MsiSource.SourceFile);
        var project = Path.Combine(staging, MsiSource.ProjectFile);
        var then = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(source, then);
        File.SetLastWriteTimeUtc(project, then);

        var (succeeded, engine) = Run(Source(publish, staging));

        Assert.True(succeeded);
        Assert.Equal(then, File.GetLastWriteTimeUtc(source));
        Assert.Equal(then, File.GetLastWriteTimeUtc(project));
        Assert.Contains(engine.Messages, message => message.EndsWith("unchanged.", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_missing_or_unusable_fact_fails_with_SPAR146_naming_its_property()
    {
        var task = Source(Publication(), Folder("staging"));
        task.Company = "";
        task.AppName = "Notes?";
        task.FileVersion = "300.0.0";
        task.RuntimeIdentifier = "linux-x64";

        var (succeeded, engine) = Run(task);

        Assert.False(succeeded);
        Assert.All(engine.Errors, error => Assert.Equal("SPAR146", error.Code));
        Assert.Collection(
            engine.Errors.Select(error => error.Message),
            message => Assert.StartsWith("The MSI package needs Company", message, StringComparison.Ordinal),
            message => Assert.StartsWith("SparAppName 'Notes?' cannot name the install folder", message, StringComparison.Ordinal),
            message => Assert.StartsWith("FileVersion '300.0.0' is not an MSI version", message, StringComparison.Ordinal),
            message => Assert.StartsWith("RuntimeIdentifier 'linux-x64' is not one the MSI is built for", message, StringComparison.Ordinal));
        Assert.False(File.Exists(Path.Combine(task.StagingDirectory, MsiSource.SourceFile)));
    }

    [Fact]
    public void A_publication_without_the_executable_fails_with_SPAR146()
    {
        var task = Source(Folder("empty"), Folder("staging"));

        var (succeeded, engine) = Run(task);

        Assert.False(succeeded);
        var error = Assert.Single(engine.Errors);
        Assert.Equal("SPAR146", error.Code);
        Assert.Contains("Notes.exe is not in", error.Message, StringComparison.Ordinal);
    }

    /// <summary>A publication with a subfolder and debug symbols, which the package leaves out.</summary>
    private string Publication()
    {
        var publish = Folder("publish");
        File.WriteAllText(Path.Combine(publish, "Notes.exe"), "MZ");
        File.WriteAllText(Path.Combine(publish, "Notes.pdb"), "symbols");
        File.WriteAllText(Path.Combine(publish, "settings.json"), "{}");
        var native = Directory.CreateDirectory(Path.Combine(publish, "runtimes", "win-x64")).FullName;
        File.WriteAllText(Path.Combine(native, "native.dll"), "MZ");
        File.WriteAllText(Path.Combine(native, "native.dbg"), "symbols");
        return publish;
    }

    private SparMsiSource Source(string publish, string staging)
    {
        var icon = Path.Combine(_folder.FullName, "app.ico");
        File.WriteAllBytes(icon, [0, 0, 1, 0]);
        return new SparMsiSource
        {
            PublishDirectory = publish,
            StagingDirectory = staging,
            WixSdk = Folder("wix"),
            OutputName = "Notes-2.5.1-x64",
            Executable = "Notes.exe",
            IconFile = icon,
            AppId = "com.example.Notes",
            AppName = "Contoso Notes",
            Company = "Contoso",
            Description = "Notes, kept",
            FileVersion = "2.5.1.0",
            RuntimeIdentifier = "win-x64",
        };
    }

    private static string? Property(XElement package, string id) =>
        (string?)package.Elements(Wix + "Property").SingleOrDefault(p => (string?)p.Attribute("Id") == id)?.Attribute("Value");

    private static XDocument Read(string path) => XDocument.Load(path);

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_folder.FullName, name)).FullName;

    private static (bool Succeeded, RecordingEngine Engine) Run(Microsoft.Build.Utilities.Task task)
    {
        var engine = new RecordingEngine();
        task.BuildEngine = engine;
        return (task.Execute(), engine);
    }
}
