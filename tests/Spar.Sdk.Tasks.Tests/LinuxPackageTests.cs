using Spar.Sdk.Tasks.Icons;
using Spar.Sdk.Tasks.Packages;

namespace Spar.Sdk.Tasks.Tests;

/// <summary>
/// The app's deb and rpm (decisions "M4a's decide-first questions", item 3, and "The distribution spike's other
/// proposals", item 2): the package's name, version and architectures, and the tree, control file and spec
/// SparLinuxLayout writes, with its checks of the facts (SPAR147). dpkg-deb and rpmbuild pack them in
/// <c>Spar.PackageTests</c>, on Linux.
/// </summary>
public sealed class LinuxPackageTests : IDisposable
{
    // A space and non-ASCII letters, as a user's home folder can have.
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("spar-linux Äpp-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Theory]
    [InlineData("com.example.Notes", "com.example.notes")]
    [InlineData("com.example.my_notes", "com.example.my-notes")]
    [InlineData("Org.Contoso.Notes2", "org.contoso.notes2")]
    public void The_package_name_is_the_app_id_in_lower_case_with_hyphens_for_underscores(string appId, string name) =>
        Assert.Equal(name, LinuxPackage.PackageName(appId));

    [Fact]
    public void An_app_id_starting_with_an_underscore_names_no_package() =>
        Assert.Null(LinuxPackage.PackageName("_contoso.Notes"));

    [Theory]
    [InlineData("1.4.0", "1.4.0")]
    [InlineData(" 1.4.0 ", "1.4.0")]
    [InlineData("1.4.0-preview.1", "1.4.0~preview.1")]
    [InlineData("0.1.0-dev", "0.1.0~dev")]
    [InlineData("1.4.0+build.7", "1.4.0+build.7")]
    [InlineData("2", "2")]
    public void The_package_version_is_the_version_with_a_tilde_for_the_prerelease_hyphen(string version, string expected) =>
        Assert.Equal(expected, LinuxPackage.PackageVersion(version));

    [Theory]
    [InlineData("")]
    [InlineData("v1.4.0")]
    [InlineData("1.4.0_beta")]
    [InlineData("1.4 beta")]
    [InlineData("1.4.0:1")]
    public void A_version_the_packages_cannot_take_has_no_package_version(string version) =>
        Assert.Null(LinuxPackage.PackageVersion(version));

    [Theory]
    [InlineData("linux-x64", "amd64", "x86_64")]
    [InlineData("linux-arm64", "arm64", "aarch64")]
    public void The_architectures_are_Debian_s_and_rpm_s_names_for_the_runtime_identifier(string rid, string deb, string rpm) =>
        Assert.Equal((deb, rpm), LinuxPackage.Architectures(rid));

    [Theory]
    [InlineData("win-x64")]
    [InlineData("linux-musl-x64")]
    [InlineData("")]
    public void Other_runtime_identifiers_have_no_architecture(string rid) =>
        Assert.Null(LinuxPackage.Architectures(rid));

    [Fact]
    public void The_tree_holds_the_publication_without_symbols_a_desktop_file_and_the_icons()
    {
        var task = Layout(Publication(), Folder("staging"));

        var (succeeded, engine) = Run(task);

        Assert.True(succeeded, string.Join("\n", engine.Errors.Select(e => e.Message)));
        var root = task.Root;
        Assert.Equal(Path.Combine(task.StagingDirectory, "root"), root);
        string[] expected =
        [
            "DEBIAN/control",
            "usr/lib/com.example.Notes/Notes",
            "usr/lib/com.example.Notes/runtimes/linux-x64/native/libnative.so",
            "usr/lib/com.example.Notes/settings.json",
            "usr/share/applications/com.example.Notes.desktop",
            .. LinuxPackage.IconSizes.Where(size => size <= 256).Select(size => $"usr/share/icons/hicolor/{size}x{size}/apps/com.example.Notes.png"),
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal), Files(root));

        var icon = PngReader.Read(File.ReadAllBytes(Path.Combine(root, "usr/share/icons/hicolor/48x48/apps/com.example.Notes.png")));
        Assert.Equal((48, 48), (icon.Width, icon.Height));
        Assert.Equal("ELF", File.ReadAllText(Path.Combine(root, "usr/lib/com.example.Notes/Notes")));
    }

    [Fact]
    public void The_desktop_file_names_the_app_its_executable_its_icon_its_window_class_and_its_categories()
    {
        var task = Layout(Publication(), Folder("staging"));

        Run(task);

        var desktop = File.ReadAllText(Path.Combine(task.Root, "usr/share/applications/com.example.Notes.desktop"));
        Assert.Equal(
            "[Desktop Entry]\nType=Application\nName=Contoso Notes\nComment=Notes kept on your own machine\n" +
            "Exec=/usr/lib/com.example.Notes/Notes\nIcon=com.example.Notes\nTerminal=false\nStartupWMClass=com.example.Notes\n" +
            "Categories=Office;Finance;\n",
            desktop);
    }

    [Fact]
    public void Declared_schemes_and_types_are_in_the_desktop_file_and_a_shared_mime_info_file_the_spec_installs()
    {
        var task = Layout(Publication(), Folder("staging"));
        task.RegistrationFile = RegistrationFileTests.WriteDeclared(Folder("obj"));

        var (succeeded, engine) = Run(task);

        Assert.True(succeeded, string.Join("\n", engine.Errors.Select(e => e.Message)));
        var desktop = File.ReadAllText(Path.Combine(task.Root, "usr/share/applications/com.example.Notes.desktop"));
        Assert.Contains("\nExec=/usr/lib/com.example.Notes/Notes --spar-open %U\n", desktop, StringComparison.Ordinal);
        Assert.EndsWith(
            "\nMimeType=x-scheme-handler/sqltool;x-scheme-handler/sqltool-beta;application/x-com.example.notes-sqlrecipe;application/sql;\n",
            desktop, StringComparison.Ordinal);

        var mimeInfo = File.ReadAllText(Path.Combine(task.Root, "usr/share/mime/packages/com.example.Notes.xml"));
        Assert.Equal(
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
            "<mime-info xmlns=\"http://www.freedesktop.org/standards/shared-mime-info\">\n" +
            "  <mime-type type=\"application/x-com.example.notes-sqlrecipe\">\n" +
            "    <comment>SQL Server [recipe]</comment>\n" +
            "    <icon name=\"com.example.Notes\" />\n" +
            "    <glob pattern=\"*.sqlrecipe\" />\n" +
            "  </mime-type>\n" +
            "</mime-info>\n",
            mimeInfo);
        Assert.Contains("\n\"/usr/share/mime/packages/com.example.Notes.xml\"\n", File.ReadAllText(task.Spec), StringComparison.Ordinal);
    }

    [Fact]
    public void Types_that_all_name_a_known_MIME_type_need_no_shared_mime_info_file()
    {
        var registration = new RegistrationFacts([], [new Spar.Generator.FileTypeRead(".md", "Markdown", false, "text/markdown")]);

        Assert.Null(LinuxRegistration.WriteMimeInfo("com.example.Notes", registration, hasIcon: true));
        Assert.Null(LinuxRegistration.WriteMimeInfo("com.example.Notes", RegistrationFacts.None, hasIcon: true));
    }

    [Theory]
    [InlineData("Utility", "Utility")]
    [InlineData(" Office ; Finance ;", "Office;Finance")]
    [InlineData("Development;IDE;Development", "Development;IDE")]
    [InlineData("AudioVideo;Player", "AudioVideo;Player")]
    public void The_categories_are_the_menu_s_names_with_one_main_category(string value, string expected) =>
        Assert.Equal(expected, string.Join(';', LinuxPackage.Categories(value)!));

    [Theory]
    [InlineData("")]
    [InlineData(" ; ")]
    [InlineData("Finance")]
    [InlineData("Office Suite")]
    [InlineData("Office;X_Tools")]
    public void Categories_without_a_main_one_or_with_other_characters_are_refused(string value) =>
        Assert.Null(LinuxPackage.Categories(value));

    [Fact]
    public void The_control_file_names_the_package_its_maintainer_its_size_and_the_host_s_libraries()
    {
        var task = Layout(Publication(), Folder("staging"));

        Run(task);

        var control = File.ReadAllText(Path.Combine(task.Root, "DEBIAN/control"));
        var installedKiB = Files(task.Root).Where(file => !file.StartsWith("DEBIAN/", StringComparison.Ordinal))
            .Sum(file => (new FileInfo(Path.Combine(task.Root, file)).Length + 1023) / 1024);
        Assert.Equal(
            "Package: com.example.notes\nVersion: 2.5.1~preview.2\nArchitecture: amd64\nMaintainer: Contoso\n" +
            $"Installed-Size: {installedKiB}\n" +
            "Depends: libgtk-4-1 (>= 4.10), libwebkitgtk-6.0-4 (>= 2.48), desktop-file-utils, shared-mime-info\n" +
            "Section: misc\nPriority: optional\nDescription: Notes kept on your own machine\n",
            control);
    }

    [Fact]
    public void The_spec_copies_the_tree_and_lists_what_it_installs()
    {
        var task = Layout(Publication(), Folder("staging"));

        Run(task);

        Assert.Equal(Path.Combine(task.StagingDirectory, LinuxPackage.SpecFile), task.Spec);
        var spec = File.ReadAllText(task.Spec);
        Assert.Contains("%global debug_package %{nil}\n%global __os_install_post %{nil}\n%global _build_id_links none\n", spec, StringComparison.Ordinal);
        Assert.Contains(
            "Name: com.example.notes\nVersion: 2.5.1~preview.2\nRelease: 1\nSummary: Notes kept on your own machine\n" +
            "License: NOASSERTION\nVendor: Contoso\nBuildArch: x86_64\n" +
            "Requires: gtk4 >= 4.10\nRequires: webkitgtk6.0 >= 2.48\nRequires: desktop-file-utils\nRequires: shared-mime-info\n",
            spec, StringComparison.Ordinal);
        Assert.Contains($"mkdir -p \"%{{buildroot}}\"\ncp -a '{task.Root}/usr' \"%{{buildroot}}/\"\n", spec, StringComparison.Ordinal);
        Assert.Contains(
            "%files\n%defattr(-,root,root,-)\n\"/usr/lib/com.example.Notes\"\n\"/usr/share/applications/com.example.Notes.desktop\"\n" +
            "\"/usr/share/icons/hicolor/16x16/apps/com.example.Notes.png\"\n",
            spec, StringComparison.Ordinal);
        Assert.EndsWith("\"/usr/share/icons/hicolor/256x256/apps/com.example.Notes.png\"\n", spec, StringComparison.Ordinal);
    }

    [Fact]
    public void The_licence_is_the_project_s_SPDX_expression_when_it_has_one()
    {
        var task = Layout(Publication(), Folder("staging"));
        task.License = "MIT OR Apache-2.0";

        Run(task);

        Assert.Contains("\nLicense: MIT OR Apache-2.0\n", File.ReadAllText(task.Spec), StringComparison.Ordinal);
    }

    [Fact]
    public void Without_an_icon_the_packages_have_none_and_the_desktop_file_names_none()
    {
        var task = Layout(Publication(), Folder("staging"));
        task.Icon = "";

        var (succeeded, _) = Run(task);

        Assert.True(succeeded);
        Assert.DoesNotContain(Files(task.Root), file => file.StartsWith("usr/share/icons/", StringComparison.Ordinal));
        Assert.DoesNotContain("Icon=", File.ReadAllText(Path.Combine(task.Root, "usr/share/applications/com.example.Notes.desktop")), StringComparison.Ordinal);
        Assert.DoesNotContain("/icons/", File.ReadAllText(task.Spec), StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_description_the_name_is_the_synopsis_and_the_desktop_file_has_no_comment()
    {
        var task = Layout(Publication(), Folder("staging"));
        task.Description = "";

        Run(task);

        Assert.EndsWith("\nDescription: Contoso Notes\n", File.ReadAllText(Path.Combine(task.Root, "DEBIAN/control")), StringComparison.Ordinal);
        Assert.Contains("\nSummary: Contoso Notes\n", File.ReadAllText(task.Spec), StringComparison.Ordinal);
        Assert.DoesNotContain("Comment=", File.ReadAllText(Path.Combine(task.Root, "usr/share/applications/com.example.Notes.desktop")), StringComparison.Ordinal);
    }

    [Fact]
    public void Project_values_are_written_as_text_in_each_file()
    {
        var publish = Publication();
        File.WriteAllText(Path.Combine(publish, "My Notes"), "ELF");
        var task = Layout(publish, Folder("staging"));
        task.Executable = "My Notes";
        task.AppName = "100% Notes\\";
        task.Company = "Contoso\nLabs";
        task.Description = "Notes at 100%\n\nKept on your machine";

        var (succeeded, engine) = Run(task);

        Assert.True(succeeded, string.Join("\n", engine.Errors.Select(e => e.Message)));
        var desktop = File.ReadAllText(Path.Combine(task.Root, "usr/share/applications/com.example.Notes.desktop"));
        Assert.Contains("\nName=100% Notes\\\\\n", desktop, StringComparison.Ordinal);
        Assert.Contains("\nComment=Notes at 100%\\n\\nKept on your machine\n", desktop, StringComparison.Ordinal);
        Assert.Contains("\nExec=\"/usr/lib/com.example.Notes/My Notes\"\n", desktop, StringComparison.Ordinal);

        var control = File.ReadAllText(Path.Combine(task.Root, "DEBIAN/control"));
        Assert.Contains("\nMaintainer: Contoso Labs\n", control, StringComparison.Ordinal);
        Assert.EndsWith("\nDescription: Notes at 100%\n .\n Kept on your machine\n", control, StringComparison.Ordinal);

        var spec = File.ReadAllText(task.Spec);
        Assert.Contains("\nSummary: Notes at 100%%\n", spec, StringComparison.Ordinal);
        Assert.Contains("\nVendor: Contoso Labs\n", spec, StringComparison.Ordinal);
        Assert.Contains("\n%description\nNotes at 100%%\n\nKept on your machine\n", spec, StringComparison.Ordinal);
    }

    [Fact]
    public void Executable_paths_with_shell_characters_are_quoted_and_escaped_in_the_desktop_file()
    {
        var publish = Publication();
        File.WriteAllText(Path.Combine(publish, "Notes$`1"), "ELF");
        var task = Layout(publish, Folder("staging"));
        task.Executable = "Notes$`1";

        Run(task);

        // The Exec value's own quoting (\$ and \`), then the string's escaping of each backslash.
        var desktop = File.ReadAllText(Path.Combine(task.Root, "usr/share/applications/com.example.Notes.desktop"));
        Assert.Contains("\nExec=\"/usr/lib/com.example.Notes/Notes\\\\$\\\\`1\"\n", desktop, StringComparison.Ordinal);
    }

    [Fact]
    public void A_staged_path_with_a_quote_or_a_percent_sign_stays_one_argument_in_the_spec()
    {
        var staging = Folder("it's 100%");
        var task = Layout(Publication(), staging);

        Run(task);

        var root = task.Root.Replace("'", "'\\''", StringComparison.Ordinal).Replace("%", "%%", StringComparison.Ordinal);
        Assert.Contains($"cp -a '{root}/usr' \"%{{buildroot}}/\"\n", File.ReadAllText(task.Spec), StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_removed_from_the_publication_leaves_the_tree()
    {
        var publish = Publication();
        var task = Layout(publish, Folder("staging"));
        Run(task);

        File.Delete(Path.Combine(publish, "settings.json"));
        var again = Layout(publish, task.StagingDirectory);
        var (succeeded, _) = Run(again);

        Assert.True(succeeded);
        Assert.DoesNotContain("usr/lib/com.example.Notes/settings.json", Files(again.Root));
    }

    [Fact]
    public void The_tree_has_the_modes_the_packages_install()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows has no Unix modes; the packages are built on Linux.");
            return;
        }

        var task = Layout(Publication(), Folder("staging"));

        Run(task);

        const UnixFileMode Executable = (UnixFileMode)0b111_101_101;
        const UnixFileMode Plain = (UnixFileMode)0b110_100_100;
        Assert.Equal(Executable, File.GetUnixFileMode(Path.Combine(task.Root, "usr/lib/com.example.Notes/Notes")));
        Assert.Equal(Plain, File.GetUnixFileMode(Path.Combine(task.Root, "usr/lib/com.example.Notes/settings.json")));
        Assert.Equal(Plain, File.GetUnixFileMode(Path.Combine(task.Root, "DEBIAN/control")));
        Assert.Equal(Executable, File.GetUnixFileMode(Path.Combine(task.Root, "usr/share/applications")));
        Assert.Equal(Executable, File.GetUnixFileMode(task.Root));
    }

    [Fact]
    public void Every_missing_or_unusable_fact_fails_at_once_naming_its_property()
    {
        var task = Layout(Publication(), Folder("staging"));
        task.Company = " ";
        task.AppName = "";
        task.AppId = "_contoso.Notes";
        task.Version = "v2";
        task.RuntimeIdentifier = "linux-musl-x64";
        task.Categories = "Finance";

        var (succeeded, engine) = Run(task);

        Assert.False(succeeded);
        Assert.All(engine.Errors, error => Assert.Equal("SPAR147", error.Code));
        string[] properties = ["Company", "SparAppName", "SparAppId '_contoso.Notes'", "Version 'v2'", "RuntimeIdentifier 'linux-musl-x64'", "SparAppCategories 'Finance'"];
        Assert.Equal(properties.Length, engine.Errors.Count);
        foreach (var (error, property) in engine.Errors.Zip(properties))
        {
            Assert.Contains(property, error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void An_unreadable_icon_fails_naming_SparAppIcon()
    {
        var task = Layout(Publication(), Folder("staging"));
        task.Icon = Path.Combine(_folder.FullName, "missing.png");

        var (succeeded, engine) = Run(task);

        Assert.False(succeeded);
        var error = Assert.Single(engine.Errors);
        Assert.Equal("SPAR147", error.Code);
        Assert.Contains("SparAppIcon", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_publication_without_the_executable_fails()
    {
        var publish = Publication();
        File.Delete(Path.Combine(publish, "Notes"));

        var (succeeded, engine) = Run(Layout(publish, Folder("staging")));

        Assert.False(succeeded);
        Assert.Contains("no executable", Assert.Single(engine.Errors).Message, StringComparison.Ordinal);
    }

    private string Publication()
    {
        var publish = Folder("publish");
        File.WriteAllText(Path.Combine(publish, "Notes"), "ELF");
        File.WriteAllText(Path.Combine(publish, "Notes.dbg"), "symbols");
        File.WriteAllText(Path.Combine(publish, "Spar.pdb"), "symbols");
        File.WriteAllText(Path.Combine(publish, "settings.json"), "{}");
        var native = Directory.CreateDirectory(Path.Combine(publish, "runtimes", "linux-x64", "native")).FullName;
        File.WriteAllText(Path.Combine(native, "libnative.so"), "ELF");
        return publish;
    }

    private SparLinuxLayout Layout(string publish, string staging)
    {
        var icon = Path.Combine(_folder.FullName, "app.png");
        var pixels = new byte[256 * 256 * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 30;
            pixels[i + 1] = (byte)(i / 1024);
            pixels[i + 2] = 200;
            pixels[i + 3] = 255;
        }

        File.WriteAllBytes(icon, PngWriter.Write(new RgbaImage(256, 256, pixels)));
        return new SparLinuxLayout
        {
            PublishDirectory = publish,
            StagingDirectory = staging,
            Executable = "Notes",
            Icon = icon,
            AppId = "com.example.Notes",
            AppName = "Contoso Notes",
            Company = "Contoso",
            Description = "Notes kept on your own machine",
            Version = "2.5.1-preview.2",
            Categories = "Office;Finance",
            RuntimeIdentifier = "linux-x64",
        };
    }

    /// <summary>The tree's files, relative to it with forward slashes, in ordinal order.</summary>
    private static List<string> Files(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToList();

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_folder.FullName, name)).FullName;

    private static (bool Succeeded, RecordingEngine Engine) Run(Microsoft.Build.Utilities.Task task)
    {
        var engine = new RecordingEngine();
        task.BuildEngine = engine;
        return (task.Execute(), engine);
    }
}
