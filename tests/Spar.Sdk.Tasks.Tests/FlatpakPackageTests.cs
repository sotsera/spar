using System.Text.Json;
using System.Xml.Linq;
using Spar.Sdk.Tasks.Icons;
using Spar.Sdk.Tasks.Packages;

namespace Spar.Sdk.Tasks.Tests;

/// <summary>
/// The app's Flatpak (decisions "M4a's decide-first questions", item 3, and "Flatpak: the user's choices"): the manifest,
/// the tree its module copies into <c>/app</c>, the desktop file and the metainfo file SparFlatpakLayout writes, with its
/// checks of the facts (SPAR148). flatpak-builder builds them in <c>Spar.PackageTests</c>, on Linux.
/// </summary>
public sealed class FlatpakPackageTests : IDisposable
{
    // A space and non-ASCII letters, as a user's home folder can have.
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("spar-flatpak Äpp-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void The_tree_mirrors_app_with_the_publication_without_symbols_the_desktop_and_metainfo_files_and_the_icons()
    {
        var task = Layout(Publication(), Folder("staging"));

        var (succeeded, engine) = Run(task);

        Assert.True(succeeded, string.Join("\n", engine.Errors.Select(e => e.Message)));
        Assert.Equal(Path.Combine(task.StagingDirectory, "com.example.Notes.json"), task.Manifest);
        Assert.Equal("x86_64", task.Architecture);
        string[] expected =
        [
            "lib/com.example.Notes/Notes",
            "lib/com.example.Notes/runtimes/linux-x64/native/libnative.so",
            "lib/com.example.Notes/settings.json",
            "share/applications/com.example.Notes.desktop",
            "share/metainfo/com.example.Notes.metainfo.xml",
            .. LinuxPackage.IconSizes.Where(size => size <= 256).Select(size => $"share/icons/hicolor/{size}x{size}/apps/com.example.Notes.png"),
        ];
        var files = Path.Combine(task.StagingDirectory, "files");
        Assert.Equal(expected.Order(StringComparer.Ordinal), Files(files));
        Assert.Equal("ELF", File.ReadAllText(Path.Combine(files, "lib/com.example.Notes/Notes")));
    }

    [Fact]
    public void The_manifest_names_the_GNOME_runtime_the_command_the_permissions_and_one_module_that_copies_the_tree()
    {
        var task = Layout(Publication(), Folder("staging"));
        task.Permissions = "--share=network; --filesystem=xdg-documents:ro;--share=ipc";

        Run(task);

        using var manifest = JsonDocument.Parse(File.ReadAllBytes(task.Manifest));
        var root = manifest.RootElement;
        Assert.Equal("com.example.Notes", root.GetProperty("id").GetString());
        Assert.Equal("org.gnome.Platform", root.GetProperty("runtime").GetString());
        Assert.Equal("51", root.GetProperty("runtime-version").GetString());
        Assert.Equal("org.gnome.Sdk", root.GetProperty("sdk").GetString());
        Assert.Equal("Notes", root.GetProperty("command").GetString());

        // Spar's permissions, then the app's, each once.
        string[] permissions = [.. FlatpakPackage.DefaultPermissions, "--share=network", "--filesystem=xdg-documents:ro"];
        Assert.Equal(permissions, root.GetProperty("finish-args").EnumerateArray().Select(e => e.GetString()));

        var module = Assert.Single(root.GetProperty("modules").EnumerateArray().ToList());
        Assert.Equal("simple", module.GetProperty("buildsystem").GetString());
        Assert.Equal(
            ["cp -a files/. /app/", "mkdir -p /app/bin", "ln -s '../lib/com.example.Notes/Notes' '/app/bin/Notes'"],
            module.GetProperty("build-commands").EnumerateArray().Select(e => e.GetString()));
        var source = Assert.Single(module.GetProperty("sources").EnumerateArray().ToList());
        Assert.Equal(("dir", "files", "files"), (source.GetProperty("type").GetString(), source.GetProperty("path").GetString(), source.GetProperty("dest").GetString()));
    }

    [Fact]
    public void The_default_permissions_are_the_display_the_GPU_and_the_D_Bus_names_of_Spar_s_own_features()
    {
        Assert.Equal(
            [
                "--share=ipc", "--socket=wayland", "--socket=fallback-x11", "--device=dri",
                "--talk-name=org.kde.StatusNotifierWatcher", "--own-name=org.kde.StatusNotifierItem-2-1",
                "--talk-name=org.freedesktop.FileManager1", "--system-talk-name=org.freedesktop.login1",
            ],
            FlatpakPackage.DefaultPermissions);
        Assert.DoesNotContain(FlatpakPackage.DefaultPermissions, permission => permission.StartsWith("--share=network", StringComparison.Ordinal)
            || permission.StartsWith("--filesystem", StringComparison.Ordinal) || permission == "--device=all");
    }

    [Fact]
    public void The_desktop_file_names_the_command_which_Flatpak_rewrites_on_export()
    {
        var task = Layout(Publication(), Folder("staging"));

        Run(task);

        var desktop = File.ReadAllText(Path.Combine(task.StagingDirectory, "files/share/applications/com.example.Notes.desktop"));
        Assert.Equal(
            "[Desktop Entry]\nType=Application\nName=Contoso Notes\nComment=Notes kept on your own machine\n" +
            "Exec=Notes\nIcon=com.example.Notes\nTerminal=false\nStartupWMClass=com.example.Notes\nCategories=Office;Finance;\n",
            desktop);
    }

    [Fact]
    public void Declared_schemes_and_types_are_in_the_exported_desktop_file_and_shared_mime_info_file()
    {
        var task = Layout(Publication(), Folder("staging"));
        task.RegistrationFile = RegistrationFileTests.WriteDeclared(Folder("obj"));

        var (succeeded, engine) = Run(task);

        Assert.True(succeeded, string.Join("\n", engine.Errors.Select(e => e.Message)));
        var desktop = File.ReadAllText(Path.Combine(task.StagingDirectory, "files/share/applications/com.example.Notes.desktop"));
        Assert.Contains("\nExec=Notes --spar-open %U\n", desktop, StringComparison.Ordinal);
        Assert.Contains("\nMimeType=x-scheme-handler/sqltool;", desktop, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(task.StagingDirectory, "files/share/mime/packages/com.example.Notes.xml")));
    }

    [Fact]
    public void Declared_notifications_export_a_D_Bus_service_file_that_starts_the_app_for_a_click()
    {
        var task = Layout(Publication(), Folder("staging"));
        var registration = Path.Combine(Folder("obj"), "spar-registration.txt");
        File.WriteAllText(registration, new RegistrationFacts([], []) { Notifications = true }.Write());
        task.RegistrationFile = registration;

        var (succeeded, engine) = Run(task);

        Assert.True(succeeded, string.Join("\n", engine.Errors.Select(e => e.Message)));
        var service = File.ReadAllText(Path.Combine(task.StagingDirectory, "files/share/dbus-1/services/com.example.Notes.service"));
        Assert.Equal("[D-BUS Service]\nName=com.example.Notes\nExec=/app/bin/Notes --spar-dbus-activated\n", service);

        // The desktop file stays an Exec one: links and files keep arriving through the app's single instance.
        var desktop = File.ReadAllText(Path.Combine(task.StagingDirectory, "files/share/applications/com.example.Notes.desktop"));
        Assert.DoesNotContain("DBusActivatable", desktop, StringComparison.Ordinal);
    }

    [Fact]
    public void A_command_with_a_space_is_quoted_in_the_service_file() =>
        Assert.Equal(
            "[D-BUS Service]\nName=com.example.Notes\nExec='/app/bin/My Notes' --spar-dbus-activated\n",
            System.Text.Encoding.UTF8.GetString(FlatpakPackage.WriteDBusService("com.example.Notes", "My Notes")));

    [Fact]
    public void The_metainfo_file_names_the_app_its_developer_its_licence_and_its_release()
    {
        var task = Layout(Publication(), Folder("staging"));
        task.License = "MIT";
        task.Description = "Notes kept on your own machine\nWith links between them";

        Run(task);

        var component = XDocument.Load(Path.Combine(task.StagingDirectory, "files/share/metainfo/com.example.Notes.metainfo.xml")).Root!;
        Assert.Equal(("component", "desktop-application"), (component.Name.LocalName, (string?)component.Attribute("type")));
        Assert.Equal("com.example.Notes", (string?)component.Element("id"));
        Assert.Equal("Contoso Notes", (string?)component.Element("name"));
        Assert.Equal("Notes kept on your own machine", (string?)component.Element("summary"));
        Assert.Equal(("com.example", "Contoso"), ((string?)component.Element("developer")!.Attribute("id"), (string?)component.Element("developer")!.Element("name")));
        Assert.Equal("CC0-1.0", (string?)component.Element("metadata_license"));
        Assert.Equal("MIT", (string?)component.Element("project_license"));
        Assert.Equal(["Notes kept on your own machine", "With links between them"], component.Element("description")!.Elements("p").Select(p => p.Value));
        Assert.Equal("com.example.Notes.desktop", (string?)component.Element("launchable"));
        Assert.Equal("oars-1.1", (string?)component.Element("content_rating")!.Attribute("type"));
        var release = component.Element("releases")!.Element("release")!;
        Assert.Equal("2.5.1-preview.2", (string?)release.Attribute("version"));
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", (string?)release.Attribute("date"));
    }

    [Fact]
    public void Without_a_publisher_or_a_licence_the_metainfo_names_neither()
    {
        var task = Layout(Publication(), Folder("staging"));
        task.Company = "";
        task.License = "";

        var (succeeded, _) = Run(task);

        Assert.True(succeeded);
        var component = XDocument.Load(Path.Combine(task.StagingDirectory, "files/share/metainfo/com.example.Notes.metainfo.xml")).Root!;
        Assert.Null(component.Element("developer"));
        Assert.Null(component.Element("project_license"));
    }

    [Fact]
    public void Project_values_are_text_in_the_metainfo_and_the_manifest()
    {
        var publish = Publication();
        File.WriteAllText(Path.Combine(publish, "My 'Notes'"), "ELF");
        var task = Layout(publish, Folder("staging"));
        task.Executable = "My 'Notes'";
        task.AppName = "Notes & <Links>";
        task.Company = "Contoso \"Labs\"";

        var (succeeded, engine) = Run(task);

        Assert.True(succeeded, string.Join("\n", engine.Errors.Select(e => e.Message)));
        var component = XDocument.Load(Path.Combine(task.StagingDirectory, "files/share/metainfo/com.example.Notes.metainfo.xml")).Root!;
        Assert.Equal("Notes & <Links>", (string?)component.Element("name"));
        Assert.Equal("Contoso \"Labs\"", (string?)component.Element("developer")!.Element("name"));

        using var manifest = JsonDocument.Parse(File.ReadAllBytes(task.Manifest));
        var commands = manifest.RootElement.GetProperty("modules")[0].GetProperty("build-commands").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Equal("ln -s '../lib/com.example.Notes/My '\\''Notes'\\''' '/app/bin/My '\\''Notes'\\'''", commands[2]);
        Assert.Equal("My 'Notes'", manifest.RootElement.GetProperty("command").GetString());
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("--share=network", "--share=network")]
    [InlineData(" --share=network ; --talk-name=org.example.Service.* ;", "--share=network|--talk-name=org.example.Service.*")]
    [InlineData("--filesystem=~/Documents:ro;--env=MODE=quiet", "--filesystem=~/Documents:ro|--env=MODE=quiet")]
    public void The_app_s_permissions_are_flatpak_s_long_options(string value, string expected) =>
        Assert.Equal(expected, string.Join('|', FlatpakPackage.Permissions(value, out _)!));

    [Theory]
    [InlineData("share=network", "share=network")]
    [InlineData("--share=network;-d", "-d")]
    [InlineData("--filesystem=~/My Documents", "--filesystem=~/My Documents")]
    [InlineData("--Share=network", "--Share=network")]
    public void Anything_else_in_the_permissions_is_refused_and_named(string value, string wrong)
    {
        Assert.Null(FlatpakPackage.Permissions(value, out var named));
        Assert.Equal(wrong, named);
    }

    [Theory]
    [InlineData("com.example.Notes", true)]
    [InlineData("org.contoso.tools.Notes", true)]
    [InlineData("com.Notes", false)]
    public void A_Flatpak_id_has_at_least_three_parts(string appId, bool valid) =>
        Assert.Equal(valid, FlatpakPackage.IsFlatpakId(appId));

    [Fact]
    public void Every_missing_or_unusable_fact_fails_at_once_naming_its_property()
    {
        var task = Layout(Publication(), Folder("staging"));
        task.AppName = "";
        task.AppId = "com.Notes";
        task.Version = " ";
        task.RuntimeIdentifier = "linux-musl-x64";
        task.Categories = "Finance";
        task.RuntimeVersion = "5 1";
        task.Permissions = "share=network";

        var (succeeded, engine) = Run(task);

        Assert.False(succeeded);
        Assert.All(engine.Errors, error => Assert.Equal("SPAR148", error.Code));
        string[] properties =
        [
            "SparAppName", "SparAppId 'com.Notes'", "Version ' '", "RuntimeIdentifier 'linux-musl-x64'", "SparAppCategories 'Finance'",
            "SparFlatpakRuntimeVersion '5 1'", "SparFlatpakPermissions 'share=network'",
        ];
        Assert.Equal(properties.Length, engine.Errors.Count);
        foreach (var (error, property) in engine.Errors.Zip(properties))
        {
            Assert.Contains(property, error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_file_removed_from_the_publication_leaves_the_tree()
    {
        var publish = Publication();
        var staging = Folder("staging");
        Run(Layout(publish, staging));
        File.Delete(Path.Combine(publish, "settings.json"));

        var task = Layout(publish, staging);
        Run(task);

        Assert.False(File.Exists(Path.Combine(staging, "files/lib/com.example.Notes/settings.json")));
    }

    [Fact]
    public void The_tree_has_the_modes_the_app_runs_with()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows has no Unix modes; the Flatpak is built on Linux.");
            return;
        }

        var task = Layout(Publication(), Folder("staging"));

        Run(task);

        const UnixFileMode Executable = (UnixFileMode)0b111_101_101;
        const UnixFileMode Plain = (UnixFileMode)0b110_100_100;
        var files = Path.Combine(task.StagingDirectory, "files");
        Assert.Equal(Executable, File.GetUnixFileMode(Path.Combine(files, "lib/com.example.Notes/Notes")));
        Assert.Equal(Plain, File.GetUnixFileMode(Path.Combine(files, "lib/com.example.Notes/settings.json")));
        Assert.Equal(Plain, File.GetUnixFileMode(Path.Combine(files, "share/metainfo/com.example.Notes.metainfo.xml")));
        Assert.Equal(Executable, File.GetUnixFileMode(Path.Combine(files, "share/applications")));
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

    private SparFlatpakLayout Layout(string publish, string staging)
    {
        var icon = Path.Combine(_folder.FullName, "app.png");
        var pixels = new byte[256 * 256 * 4];
        Array.Fill(pixels, (byte)200);
        File.WriteAllBytes(icon, PngWriter.Write(new RgbaImage(256, 256, pixels)));
        return new SparFlatpakLayout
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
            RuntimeVersion = "51",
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
