using System.Globalization;
using System.Security.Cryptography;

namespace Spar.PackageTests;

/// <summary>
/// A new app's deb and rpm on Linux (decisions "M4a's decide-first questions", item 3, and "The distribution spike's
/// other proposals", items 2 and 5), as the packages guide (<c>docs/guide/packages.md</c>) makes them: its facts block
/// added to the project, one publish with <c>SparPackages=deb;rpm</c> from a folder with a space and non-ASCII letters,
/// and a signing command from the environment that records each file it is given. dpkg-deb and rpm read the packages
/// back: the published executable under <c>/usr/lib/&lt;app id&gt;/</c>, owned by root with its mode, the desktop file,
/// the icons, the dependencies and the facts. A second app is published as a Flatpak where flatpak-builder and the GNOME
/// runtime are installed, and its build folder read back. Installing them happens only in containers (the packaging
/// spike's Linux session; <c>docs/evidence/m4a-flatpak.md</c>).
/// </summary>
public sealed class LinuxPackagesTests(Consumer consumer) : IDisposable
{
    private const string App = "Ledger";
    private const string AppId = "com.example.Ledger";

    // flatpak-builder's build folder holds links out of it (var/run is /run): a walk that followed them reached the
    // runner's root-only /run/docker and failed with UnauthorizedAccessException on GitHub's Ubuntu runner.
    private static readonly EnumerationOptions WithoutLinks = new()
    {
        RecurseSubdirectories = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    [Fact]
    public async Task The_publication_and_the_packages_hold_no_Windows_host_symbols()
    {
        var app = await PackagedAsync();

        Assert.Equal([$"{app.Name}.deb", $"{app.Name}.rpm"], app.PackageFiles());
        // From packages, a NativeAOT publication holds only the executable and its .dbg; the hosts' .pdb files appear in
        // source mode, where the packaging spike's Linux build lists the publication (docs/evidence/m4a-linux-packages.md).
        Assert.False(File.Exists(Path.Combine(app.Publish, "Spar.Windows.pdb")), "The Linux publication carries the Windows host's symbols.");
    }

    [Fact]
    public async Task The_signing_command_signs_the_executable_then_each_package()
    {
        var app = await PackagedAsync();

        string[] signed = [Path.Combine(app.Publish, App), Path.Combine(app.Packages, $"{app.Name}.deb"), Path.Combine(app.Packages, $"{app.Name}.rpm")];
        Assert.Equal(signed, File.ReadAllLines(app.SignedList));
    }

    [Fact]
    public async Task The_deb_holds_the_executable_the_desktop_file_and_the_icons_with_its_facts_and_dependencies()
    {
        var app = await PackagedAsync();
        var deb = Path.Combine(app.Packages, $"{app.Name}.deb");

        var control = await RunAsync(app, "dpkg-deb", "--field", deb);
        Assert.Contains("Package: com.example.ledger\n", control, StringComparison.Ordinal);
        Assert.Contains($"Version: {app.Facts.Version}\n", control, StringComparison.Ordinal);
        Assert.Contains("Architecture: amd64\n", control, StringComparison.Ordinal);
        Assert.Contains($"Maintainer: {app.Facts.Company}\n", control, StringComparison.Ordinal);
        Assert.Contains("Depends: libgtk-4-1 (>= 4.10), libwebkitgtk-6.0-4 (>= 2.48), desktop-file-utils, shared-mime-info\n", control, StringComparison.Ordinal);
        Assert.EndsWith($"\nDescription: {app.Facts.Description}", control, StringComparison.Ordinal);

        // Every entry owned by root, the executable 0755.
        var contents = await RunAsync(app, "dpkg-deb", "--contents", deb);
        var entries = contents.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToList();
        Assert.All(entries, entry => Assert.Equal("root/root", entry[1]));
        Assert.Contains(entries, entry => entry[0] == "-rwxr-xr-x" && entry[^1] == $"./usr/lib/{AppId}/{App}");
        Assert.Contains(entries, entry => entry[0] == "-rw-r--r--" && entry[^1] == $"./usr/share/applications/{AppId}.desktop");
        Assert.Contains(entries, entry => entry[^1] == $"./usr/share/icons/hicolor/256x256/apps/{AppId}.png");
        Assert.DoesNotContain(entries, entry => entry[^1].EndsWith(".pdb", StringComparison.Ordinal) || entry[^1].EndsWith(".dbg", StringComparison.Ordinal));

        var extracted = Path.Combine(consumer.RunRoot, "deb-extracted");
        await RunAsync(app, "dpkg-deb", "-x", deb, extracted);
        Assert.Equal(File.ReadAllBytes(Path.Combine(app.Publish, App)), File.ReadAllBytes(Path.Combine(extracted, "usr", "lib", AppId, App)));
        var desktop = File.ReadAllText(Path.Combine(extracted, "usr", "share", "applications", $"{AppId}.desktop"));
        Assert.Contains($"\nName={app.Facts.Name}\n", desktop, StringComparison.Ordinal);
        Assert.Contains($"\nExec=/usr/lib/{AppId}/{App}\n", desktop, StringComparison.Ordinal);
        Assert.Contains($"\nIcon={AppId}\n", desktop, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_rpm_holds_the_same_files_owned_by_root_with_its_facts_and_requirements()
    {
        var app = await PackagedAsync();
        var rpm = Path.Combine(app.Packages, $"{app.Name}.rpm");

        var info = await RunAsync(app, "rpm", "-qp", "--queryformat", "%{NAME}|%{VERSION}|%{RELEASE}|%{ARCH}|%{VENDOR}|%{LICENSE}|%{SUMMARY}", rpm);
        Assert.Equal($"com.example.ledger|{app.Facts.Version}|1|x86_64|{app.Facts.Company}|NOASSERTION|{app.Facts.Description}", info);

        var requires = (await RunAsync(app, "rpm", "-qp", "--requires", rpm)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains("gtk4 >= 4.10", requires);
        Assert.Contains("webkitgtk6.0 >= 2.48", requires);
        Assert.Contains("desktop-file-utils", requires);
        Assert.Contains("shared-mime-info", requires);

        // --dump: path size mtime digest mode owner group …; the executable's digest is its SHA-256.
        var dump = (await RunAsync(app, "rpm", "-qp", "--dump", rpm)).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(' ')).ToDictionary(fields => fields[0]);
        var executable = dump[$"/usr/lib/{AppId}/{App}"];
        var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(app.Publish, App))));
        Assert.Equal(hash, executable[3]);
        Assert.Equal("0100755", executable[4]);
        Assert.All(dump.Values, fields => Assert.Equal(("root", "root"), (fields[5], fields[6])));
        Assert.Contains($"/usr/share/applications/{AppId}.desktop", dump.Keys);
        Assert.Contains($"/usr/share/icons/hicolor/48x48/apps/{AppId}.png", dump.Keys);
        Assert.DoesNotContain(dump.Keys, path => path.StartsWith("/usr/lib/.build-id", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_flatpak_holds_the_executable_the_menu_entry_the_metainfo_and_the_sandbox_the_app_asks_for()
    {
        var app = await FlatpakAsync();

        Assert.Equal([$"{app.Name}.flatpak"], app.PackageFiles());
        string[] signed = [Path.Combine(app.Publish, App), Path.Combine(app.Packages, $"{app.Name}.flatpak")];
        Assert.Equal(signed, File.ReadAllLines(app.SignedList));

        // flatpak-builder's build folder, beside the manifest Spar wrote: what the bundle's commit holds.
        var staging = Directory.GetDirectories(Path.Combine(app.Root, App, "obj"), "spar", WithoutLinks)
            .Select(spar => Path.Combine(spar, "flatpak")).Single(Directory.Exists);
        var files = Path.Combine(staging, "build", "files");
        Assert.Equal(File.ReadAllBytes(Path.Combine(app.Publish, App)), File.ReadAllBytes(Path.Combine(files, "lib", AppId, App)));
        Assert.Empty(Directory.EnumerateFiles(files, "*.dbg", WithoutLinks));
        var desktop = File.ReadAllText(Path.Combine(files, "share", "applications", $"{AppId}.desktop"));
        Assert.Contains($"\nExec={App}\n", desktop, StringComparison.Ordinal);
        Assert.Contains("\nCategories=Office;Finance;\n", desktop, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(files, "share", "icons", "hicolor", "256x256", "apps", $"{AppId}.png")), "The icon is missing.");

        // The metainfo, which flatpak-builder's AppStream step composed into the catalogue software centres read.
        var metainfo = File.ReadAllText(Path.Combine(files, "share", "metainfo", $"{AppId}.metainfo.xml"));
        Assert.Contains($"<name>{app.Facts.Company}</name>", metainfo, StringComparison.Ordinal);
        Assert.Contains($"<release version=\"{app.Facts.Version}\"", metainfo, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(files, "share", "app-info", "xmls", $"{AppId}.xml.gz")), "No AppStream catalogue was composed.");

        var metadata = File.ReadAllLines(Path.Combine(staging, "build", "metadata"));
        Assert.Contains($"name={AppId}", metadata);
        Assert.Contains($"command={App}", metadata);
        Assert.Contains("runtime=org.gnome.Platform/x86_64/51", metadata);
        Assert.Contains("org.kde.StatusNotifierWatcher=talk", metadata);
        Assert.Contains("org.freedesktop.login1=talk", metadata);
        var shared = metadata.Single(line => line.StartsWith("shared=", StringComparison.Ordinal))["shared=".Length..].Split(';', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["ipc", "network"], shared.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_wrong_package_request_fails_before_NativeAOT_with_the_property_to_fix()
    {
        var app = await PackagedAsync();

        (string[] Arguments, string Code, string Text)[] cases =
        [
            (["-p:SparPackages=msi"], "SPAR141", "SparPackages names a Windows format (exe, msix or msi), which is built on Windows"),
            (["-p:SparPackages=flatpak", "-p:SparAppId=example.Ledger"], "SPAR148", "SparAppId 'example.Ledger' cannot name a Flatpak, whose ids have at least three parts"),
        ];
        foreach (var (arguments, code, text) in cases)
        {
            var (exit, output) = await consumer.DotnetInAsync(app.Root, "", ["publish", App, "-c", "Release", "-nologo", .. arguments]);

            Assert.True(exit != 0, output);
            Assert.Contains($"error {code}: {text}", output, StringComparison.Ordinal);
            Assert.DoesNotContain("Generating native code", output, StringComparison.Ordinal);
        }
    }

    public void Dispose() => consumer.Report(TestContext.Current.TestState?.Result == TestResult.Passed);

    private async Task<string> RunAsync(PackagedApp app, string tool, params string[] arguments)
    {
        var (exit, output) = await Tool.RunAsync(app.Root, tool, arguments, consumer.Environment);
        Assert.True(exit == 0, $"{tool} {string.Join(' ', arguments)}: {output}");
        return output.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
    }

    /// <summary>The new app with the guide's facts in its project, published once per run with both packages.</summary>
    private Task<PackagedApp> PackagedAsync()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The deb and rpm packages are built on Linux.");
        return consumer.OnceAsync("linux-packages", () => PublishAsync("Packaged Äpp", "deb%3Brpm"));
    }

    /// <summary>
    /// A second new app, published once per run as a Flatpak with menu categories and a permission of its own, where
    /// flatpak-builder and the GNOME runtime and SDK are installed (CI's Linux package-test lane installs them).
    /// </summary>
    private async Task<PackagedApp> FlatpakAsync()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The Flatpak is built on Linux.");
        var (found, _) = await Tool.RunAsync(consumer.RunRoot, "sh",
            ["-c", "command -v flatpak-builder && flatpak info org.gnome.Sdk//51 && flatpak info org.gnome.Platform//51"], consumer.Environment);
        Assert.SkipUnless(found == 0, "flatpak-builder, or the GNOME 51 runtime and SDK, are not installed.");
        return await consumer.OnceAsync("linux-flatpak",
            () => PublishAsync("Flatpak Äpp", "flatpak", "-p:SparAppCategories=Office%3BFinance", "-p:SparFlatpakPermissions=--share=network"));
    }

    private async Task<PackagedApp> PublishAsync(string folder, string formats, params string[] properties)
    {
        var root = Path.Combine(consumer.RunRoot, folder);
        var (created, createOutput) = await consumer.NewAppAsync(root, "-n", App);
        Assert.True(created == 0, createOutput);
        ConsumerFiles.WriteNugetConfig(root, consumer.Feed);

        var guide = GuideSnippets.ReadPage(GuideSnippets.PackagesPage(consumer.Repository));
        var facts = AppPackagesTests.PackageFacts.From(guide[GuideSnippets.PackageFacts]);
        var project = Path.Combine(root, App, $"{App}.csproj");
        File.WriteAllText(project, GuideSnippets.AddTo(File.ReadAllText(project), guide, GuideSnippets.PackageFacts));
        var icon = Path.Combine(root, App, facts.Icon);
        Directory.CreateDirectory(Path.GetDirectoryName(icon)!);
        File.Copy(Path.Combine(consumer.Repository, "tests", "apps", "WindowHost", "assets", "app.png"), icon);

        // A stand-in for a signing command: it records each file, as the guide's commands sign one.
        var signed = Path.Combine(consumer.RunRoot, "Signed Fïles", $"{formats.Replace("%3B", "-", StringComparison.Ordinal)}.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(signed)!);
        var environment = new Dictionary<string, string>(consumer.Environment)
        {
            ["SparSignCommand"] = $"printf '%s\\n' {{file}} >> '{signed}'",
        };
        var (exit, output) = await Tool.RunAsync(root, "dotnet", ["publish", App, "-c", "Release", "-nologo", $"-p:SparPackages={formats}", .. properties], environment);
        Assert.True(exit == 0, output);

        var packaged = new PackagedApp(root, facts, signed);
        var sizes = packaged.PackageFiles().Select(file => string.Create(CultureInfo.InvariantCulture, $"{Path.GetExtension(file)[1..]} {new FileInfo(Path.Combine(packaged.Packages, file)).Length:N0} B"));
        consumer.Measure(string.Create(CultureInfo.InvariantCulture,
            $"linux packages ({formats}): executable {new FileInfo(Path.Combine(packaged.Publish, App)).Length:N0} B, {string.Join(", ", sizes)}"));
        return packaged;
    }

    private sealed class PackagedApp(string root, AppPackagesTests.PackageFacts facts, string signedList)
    {
        public string Root { get; } = root;

        public AppPackagesTests.PackageFacts Facts { get; } = facts;

        /// <summary>The files the signing command was given, one per line.</summary>
        public string SignedList { get; } = signedList;

        public string Name => $"{App}-{Facts.Version}-x64";

        public string Packages => Path.Combine(Root, App, "bin", "Production", "packages");

        public string Publish => Directory.GetDirectories(Path.Combine(Root, App, "bin", "Production"), "publish", SearchOption.AllDirectories).Single();

        public IReadOnlyList<string> PackageFiles() =>
            [.. Directory.EnumerateFiles(Packages).Select(Path.GetFileName).Order(StringComparer.Ordinal)!];
    }
}
