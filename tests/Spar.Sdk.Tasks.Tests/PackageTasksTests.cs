using System.Xml.Linq;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Spar.Sdk.Tasks.Icons;
using Spar.Sdk.Tasks.Packages;

namespace Spar.Sdk.Tasks.Tests;

/// <summary>
/// The app's packages (decision "M4a's decide-first questions", items 3 and 6): the MSIX manifest Spar writes, the
/// folder SparMsixLayout lays out for makeappx with its checks of the facts (SPAR143), and SparSign's command (its
/// quoting, its failure, SPAR144, and a command line that never reaches the log).
/// </summary>
public sealed class PackageTasksTests : IDisposable
{
    private static readonly XNamespace Foundation = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
    private static readonly XNamespace Uap = "http://schemas.microsoft.com/appx/manifest/uap/windows10";
    private static readonly XNamespace Restricted = "http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities";
    private static readonly XNamespace Virtualization = "http://schemas.microsoft.com/appx/manifest/virtualization/windows10";

    // A space and non-ASCII letters, as a user's documents folder can have.
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("spar-packages Äpp-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Theory]
    [InlineData("com.example.Notes", "com.example.Notes")]
    [InlineData("com.example.my_app", "com.example.my-app")]
    [InlineData("abc", "abc")]
    public void The_package_name_is_the_app_id_with_hyphens_for_underscores(string appId, string name) =>
        Assert.Equal(name, MsixManifest.PackageName(appId));

    [Theory]
    [InlineData("ab")]
    [InlineData("com.example.a_name_that_is_far_too_long_for_msix_to_take")]
    public void An_app_id_outside_MSIX_s_name_lengths_has_no_package_name(string appId) =>
        Assert.Null(MsixManifest.PackageName(appId));

    [Theory]
    [InlineData("1.2.0.0", "1.2.0.0")]
    [InlineData("1.2", "1.2.0.0")]
    [InlineData(" 3.4.5.6 ", "3.4.5.6")]
    [InlineData("01.2.3", "1.2.3.0")]
    [InlineData("65535.0.0.65535", "65535.0.0.65535")]
    public void The_package_version_is_four_numbers_from_FileVersion(string fileVersion, string version) =>
        Assert.Equal(version, MsixManifest.PackageVersion(fileVersion));

    [Theory]
    [InlineData("")]
    [InlineData("1.2.3.65536")]
    [InlineData("1.2.3.4.5")]
    [InlineData("1.2.0-beta")]
    [InlineData("1..2")]
    [InlineData("1.-2")]
    [InlineData("1.٢")]
    public void A_FileVersion_MSIX_cannot_take_has_no_package_version(string fileVersion) =>
        Assert.Null(MsixManifest.PackageVersion(fileVersion));

    [Theory]
    [InlineData("CN=Contoso, O=Contoso, C=US", true)]
    [InlineData("cn = Contoso", true)]
    [InlineData("Contoso", false)]
    [InlineData("O=Contoso, CN=Contoso", false)]
    [InlineData("CN=", false)]
    public void The_publisher_is_a_certificate_subject_that_starts_with_its_common_name(string publisher, bool valid) =>
        Assert.Equal(valid, MsixManifest.IsPublisher(publisher));

    [Fact]
    public void The_manifest_names_the_app_Windows_11_the_data_root_s_exclusion_and_the_two_capabilities()
    {
        var facts = new MsixFacts("com.example.my_app", "Tom & Jerry's <Notes>", "CN=Contoso, O=Contoso, C=US", "Contoso & Co",
            "Notes \"quoted\"", "1.4.0.0", "arm64", "My App.exe", RegistrationFacts.None);

        var bytes = MsixManifest.Write(facts);
        var text = System.Text.Encoding.UTF8.GetString(bytes);
        var package = XDocument.Parse(text).Root!;

        Assert.False(bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]), "No byte order mark.");
        Assert.DoesNotContain('\r', text);
        Assert.EndsWith(">\n", text, StringComparison.Ordinal);

        var identity = package.Element(Foundation + "Identity")!;
        Assert.Equal("com.example.my-app", (string?)identity.Attribute("Name"));
        Assert.Equal("CN=Contoso, O=Contoso, C=US", (string?)identity.Attribute("Publisher"));
        Assert.Equal("1.4.0.0", (string?)identity.Attribute("Version"));
        Assert.Equal("arm64", (string?)identity.Attribute("ProcessorArchitecture"));

        var properties = package.Element(Foundation + "Properties")!;
        Assert.Equal("Tom & Jerry's <Notes>", properties.Element(Foundation + "DisplayName")!.Value);
        Assert.Equal("Contoso & Co", properties.Element(Foundation + "PublisherDisplayName")!.Value);
        Assert.Equal(@"Assets\StoreLogo.png", properties.Element(Foundation + "Logo")!.Value);
        var excluded = properties.Descendants(Virtualization + "ExcludedDirectory").Single();
        Assert.Equal(@"$(KnownFolder:LocalAppData)\com.example.my_app", excluded.Value);

        var family = package.Element(Foundation + "Dependencies")!.Element(Foundation + "TargetDeviceFamily")!;
        Assert.Equal("Windows.Desktop", (string?)family.Attribute("Name"));
        Assert.Equal("10.0.22000.0", (string?)family.Attribute("MinVersion"));

        var application = package.Descendants(Foundation + "Application").Single();
        Assert.Equal("My App.exe", (string?)application.Attribute("Executable"));
        Assert.Equal("Windows.FullTrustApplication", (string?)application.Attribute("EntryPoint"));
        var visual = application.Element(Uap + "VisualElements")!;
        Assert.Equal("Tom & Jerry's <Notes>", (string?)visual.Attribute("DisplayName"));
        Assert.Equal("Notes \"quoted\"", (string?)visual.Attribute("Description"));
        Assert.Equal(@"Assets\Square150x150Logo.png", (string?)visual.Attribute("Square150x150Logo"));
        Assert.Equal(@"Assets\Square44x44Logo.png", (string?)visual.Attribute("Square44x44Logo"));

        var capabilities = package.Element(Foundation + "Capabilities")!.Elements(Restricted + "Capability").Select(c => (string?)c.Attribute("Name"));
        Assert.Equal(["runFullTrust", "unvirtualizedResources"], capabilities);
    }

    [Fact]
    public void The_manifest_starts_the_app_with_Spar_s_arguments_for_each_scheme_and_file_type()
    {
        XNamespace uap3 = "http://schemas.microsoft.com/appx/manifest/uap/windows10/3";
        var registration = new RegistrationFacts(["sqltool"], [new Spar.Generator.FileTypeRead(".sqlrecipe", "SQL Server recipe", true, null)]);
        var facts = new MsixFacts("com.example.SqlTool", "SQL Tool", "CN=Contoso", "Contoso", "A tool", "1.0.0.0", "x64", "SqlTool.exe", registration);

        var package = XDocument.Parse(System.Text.Encoding.UTF8.GetString(MsixManifest.Write(facts))).Root!;

        Assert.Equal("uap uap3 rescap virtualization desktop com", (string?)package.Attribute("IgnorableNamespaces"));
        var extensions = package.Descendants(Foundation + "Application").Single().Element(Foundation + "Extensions")!.Elements(Uap + "Extension").ToList();
        Assert.Equal(["windows.protocol", "windows.fileTypeAssociation"], extensions.Select(e => (string?)e.Attribute("Category")));

        var protocol = extensions[0].Element(uap3 + "Protocol")!;
        Assert.Equal(("sqltool", "--spar-link \"%1\"", "SQL Tool"),
            ((string?)protocol.Attribute("Name"), (string?)protocol.Attribute("Parameters"), protocol.Element(Uap + "DisplayName")!.Value));

        var type = extensions[1].Element(uap3 + "FileTypeAssociation")!;
        Assert.Equal(("sqlrecipe", "--spar-file \"%1\"", "Document"),
            ((string?)type.Attribute("Name"), (string?)type.Attribute("Parameters"), (string?)type.Attribute("MultiSelectModel")));
        Assert.Equal("SQL Server recipe", type.Element(Uap + "DisplayName")!.Value);
        Assert.Equal([".sqlrecipe"], type.Element(Uap + "SupportedFileTypes")!.Elements(Uap + "FileType").Select(f => f.Value));
    }

    [Fact]
    public void Notifications_add_the_toast_activator_s_com_server_and_activation_under_the_app_id_s_clsid()
    {
        XNamespace com = "http://schemas.microsoft.com/appx/manifest/com/windows10";
        XNamespace desktop = "http://schemas.microsoft.com/appx/manifest/desktop/windows10";
        var registration = RegistrationFacts.None with { Notifications = true };
        var facts = new MsixFacts("com.example.SqlTool", "SQL Tool", "CN=Contoso", "Contoso", "A tool", "1.0.0.0", "x64", "SqlTool.exe", registration);

        var package = XDocument.Parse(System.Text.Encoding.UTF8.GetString(MsixManifest.Write(facts))).Root!;

        // The app id's CLSID (ToastActivatorId), which every package and the running app name.
        const string clsid = "1D7FDC65-1E4F-5B2D-9EC0-C1F30CEA7CD5";
        var extensions = package.Descendants(Foundation + "Application").Single().Element(Foundation + "Extensions")!.Elements().ToList();
        Assert.Equal(["windows.comServer", "windows.toastNotificationActivation"], extensions.Select(e => (string?)e.Attribute("Category")));

        var server = extensions[0].Element(com + "ComServer")!.Element(com + "ExeServer")!;
        Assert.Equal(("SqlTool.exe", "-ToastActivated"), ((string?)server.Attribute("Executable"), (string?)server.Attribute("Arguments")));
        Assert.Equal([clsid], server.Elements(com + "Class").Select(c => (string?)c.Attribute("Id")));
        Assert.Equal(clsid, (string?)extensions[1].Element(desktop + "ToastNotificationActivation")!.Attribute("ToastActivatorCLSID"));
    }

    [Fact]
    public void Without_schemes_or_file_types_the_application_has_no_extensions()
    {
        var facts = new MsixFacts("com.example.SqlTool", "SQL Tool", "CN=Contoso", "Contoso", "A tool", "1.0.0.0", "x64", "SqlTool.exe", RegistrationFacts.None);

        var package = XDocument.Parse(System.Text.Encoding.UTF8.GetString(MsixManifest.Write(facts))).Root!;

        Assert.Null(package.Descendants(Foundation + "Application").Single().Element(Foundation + "Extensions"));
    }

    [Fact]
    public void The_layout_is_the_publication_without_symbols_with_the_manifest_and_the_logos()
    {
        var publish = Folder("publish");
        File.WriteAllText(Path.Combine(publish, "Notes.exe"), "the executable");
        File.WriteAllText(Path.Combine(publish, "Notes.pdb"), "symbols");
        File.WriteAllText(Path.Combine(publish, "Native.dbg"), "symbols");
        Directory.CreateDirectory(Path.Combine(publish, "data"));
        File.WriteAllText(Path.Combine(publish, "data", "words.txt"), "words");
        var staging = Folder("staging");
        File.WriteAllText(Path.Combine(staging, "stale.txt"), "from an earlier publish");

        var (succeeded, engine) = Run(Layout(publish, staging));

        Assert.True(succeeded, string.Join("\n", engine.Errors.Select(e => e.Message)));
        Assert.Equal(
            ["AppxManifest.xml", "Assets/Square150x150Logo.png", "Assets/Square44x44Logo.png", "Assets/StoreLogo.png", "Notes.exe", "data/words.txt"],
            Files(staging));
        Assert.Equal("the executable", File.ReadAllText(Path.Combine(staging, "Notes.exe")));
        foreach (var (file, size) in MsixManifest.Logos)
        {
            var logo = PngReader.Read(File.ReadAllBytes(Path.Combine(staging, file)));
            Assert.Equal((size, size), (logo.Width, logo.Height));
        }

        var manifest = XDocument.Load(Path.Combine(staging, "AppxManifest.xml")).Root!;
        Assert.Equal("2.5.1.0", (string?)manifest.Element(Foundation + "Identity")!.Attribute("Version"));
        Assert.Equal("x64", (string?)manifest.Element(Foundation + "Identity")!.Attribute("ProcessorArchitecture"));
    }

    [Fact]
    public void Every_missing_fact_is_named_by_its_property_and_nothing_is_laid_out()
    {
        var publish = Folder("publish");
        File.WriteAllText(Path.Combine(publish, "Notes.exe"), "the executable");
        var staging = Path.Combine(_folder.FullName, "staging");
        var task = Layout(publish, staging);
        task.Company = "";
        task.Description = "  ";
        task.AppName = "";
        task.Publisher = "";
        task.Icon = "";

        var (succeeded, engine) = Run(task);

        Assert.False(succeeded);
        Assert.All(engine.Errors, error => Assert.Equal("SPAR143", error.Code));
        string[] properties = ["Company", "Description", "SparAppName", "SparMsixPublisher", "SparAppIcon"];
        Assert.Equal(properties.Length, engine.Errors.Count);
        Assert.All(properties, property => Assert.Contains(engine.Errors, error => error.Message!.StartsWith($"The MSIX package needs {property},", StringComparison.Ordinal)));
        Assert.False(Directory.Exists(staging));
    }

    [Theory]
    [InlineData("Publisher", "Contoso", "SparMsixPublisher 'Contoso' is not a certificate subject")]
    [InlineData("AppId", "com.example.a_name_that_is_far_too_long_for_msix_to_take", "SparAppId 'com.example.a_name_that_is_far_too_long_for_msix_to_take' is longer")]
    [InlineData("FileVersion", "2.5.1-beta", "FileVersion '2.5.1-beta' is not an MSIX version")]
    [InlineData("RuntimeIdentifier", "linux-x64", "RuntimeIdentifier 'linux-x64' is not one MSIX is built for")]
    [InlineData("Icon", "missing.png", "SparAppIcon 'missing.png' cannot be read")]
    [InlineData("Executable", "Other.exe", "The MSIX package has no executable to pack: Other.exe is not in")]
    public void A_fact_MSIX_cannot_use_fails_with_its_property_and_value(string parameter, string value, string message)
    {
        var publish = Folder("publish");
        File.WriteAllText(Path.Combine(publish, "Notes.exe"), "the executable");
        var task = Layout(publish, Path.Combine(_folder.FullName, "staging"));
        var icon = parameter == "Icon" ? Path.Combine(_folder.FullName, value) : null;
        switch (parameter)
        {
            case "Publisher": task.Publisher = value; break;
            case "AppId": task.AppId = value; break;
            case "FileVersion": task.FileVersion = value; break;
            case "RuntimeIdentifier": task.RuntimeIdentifier = value; break;
            case "Icon": task.Icon = icon!; break;
            default: task.Executable = value; break;
        }

        var (succeeded, engine) = Run(task);

        Assert.False(succeeded);
        var error = Assert.Single(engine.Errors);
        Assert.Equal("SPAR143", error.Code);
        Assert.Contains(icon is null ? message : message.Replace("missing.png", icon, StringComparison.Ordinal), error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_checksum_beside_a_file_is_sha256sum_s_line_with_one_LF()
    {
        var file = Save("Notes Äpp-1.0.0-x64.exe", "the executable");

        var (succeeded, _) = Run(new SparChecksum { Files = [new TaskItem(file)] });

        Assert.True(succeeded);
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("the executable"u8));
        Assert.Equal($"{hash}  Notes Äpp-1.0.0-x64.exe\n", File.ReadAllText($"{file}.sha256"));
    }

    [Theory]
    [InlineData("signtool sign /fd SHA256 {file}", "signtool sign /fd SHA256 \"C:\\a b\\Notes.msix\"")]
    [InlineData("signtool sign \"{file}\"", "signtool sign \"C:\\a b\\Notes.msix\"")]
    [InlineData("tool {file} --again {file}", "tool \"C:\\a b\\Notes.msix\" --again \"C:\\a b\\Notes.msix\"")]
    public void The_signing_command_gets_the_file_s_path_in_one_pair_of_quotes(string command, string expected) =>
        Assert.Equal(expected, SparSign.ForFile(command, @"C:\a b\Notes.msix"));

    [Fact]
    public void A_signing_command_without_its_file_fails_before_running()
    {
        var file = Save("Notes.exe", "unsigned");
        var task = new SparSign { Command = "signtool sign /a", Files = [new TaskItem(file)], WorkingDirectory = _folder.FullName };

        var (succeeded, engine) = Run(task);

        Assert.False(succeeded);
        Assert.Equal("SPAR144", Assert.Single(engine.Errors).Code);
        Assert.Equal("unsigned", File.ReadAllText(file));
    }

    [Fact]
    public void The_signing_command_runs_once_per_file_in_order_through_the_shell()
    {
        var first = Save("Notes Äpp.exe", "");
        var second = Save("Notes Äpp.msix", "");
        var log = Path.Combine(_folder.FullName, "signed.txt");
        var command = OperatingSystem.IsWindows()
            ? $"(echo signed {{file}})>>\"{log}\""
            : $"printf 'signed %s\\n' {{file}} >>\"{log}\"";
        var task = new SparSign { Command = command, Files = [new TaskItem(first), new TaskItem(second)], WorkingDirectory = _folder.FullName };

        var (succeeded, engine) = Run(task);

        Assert.True(succeeded, string.Join("\n", engine.Errors.Select(e => e.Message)));
        var quote = OperatingSystem.IsWindows() ? "\"" : "";
        Assert.Equal([$"signed {quote}{first}{quote}", $"signed {quote}{second}{quote}"], File.ReadAllLines(log).Select(line => line.TrimEnd()));
        Assert.Contains(engine.Messages, message => message.StartsWith($"Spar: signed {first} (", StringComparison.Ordinal));
    }

    [Fact]
    public void A_failed_signing_command_fails_with_its_exit_code_and_output_but_never_the_command_line()
    {
        var file = Save("Notes.exe", "");
        var command = OperatingSystem.IsWindows()
            ? "echo the certificate is not valid & exit /b 3 & rem --password hunter2 {file}"
            : "echo the certificate is not valid; exit 3 # --password hunter2 {file}";
        var task = new SparSign { Command = command, Files = [new TaskItem(file)], WorkingDirectory = _folder.FullName };

        var (succeeded, engine) = Run(task);

        Assert.False(succeeded);
        var error = Assert.Single(engine.Errors);
        Assert.Equal("SPAR144", error.Code);
        Assert.Contains("exit code 3", error.Message, StringComparison.Ordinal);
        Assert.Contains(file, error.Message, StringComparison.Ordinal);
        Assert.Contains("the certificate is not valid", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(engine.Messages.Append(error.Message!), message => message.Contains("hunter2", StringComparison.Ordinal));
    }

    private SparMsixLayout Layout(string publish, string staging)
    {
        var icon = Path.Combine(_folder.FullName, "app.png");
        var pixels = new byte[256 * 256 * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 200;
            pixels[i + 1] = (byte)(i / 1024);
            pixels[i + 2] = 40;
            pixels[i + 3] = 255;
        }

        File.WriteAllBytes(icon, PngWriter.Write(new RgbaImage(256, 256, pixels)));
        return new SparMsixLayout
        {
            PublishDirectory = publish,
            StagingDirectory = staging,
            Executable = "Notes.exe",
            Icon = icon,
            AppId = "com.example.Notes",
            AppName = "Notes",
            Publisher = "CN=Contoso, O=Contoso, C=US",
            Company = "Contoso",
            Description = "Notes, kept",
            FileVersion = "2.5.1.0",
            RuntimeIdentifier = "win-x64",
        };
    }

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_folder.FullName, name)).FullName;

    private string Save(string name, string text)
    {
        var path = Path.Combine(_folder.FullName, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static IReadOnlyList<string> Files(string folder) =>
        [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)];

    private static (bool Succeeded, RecordingEngine Engine) Run(Microsoft.Build.Utilities.Task task)
    {
        var engine = new RecordingEngine();
        task.BuildEngine = engine;
        return (task.Execute(), engine);
    }
}
