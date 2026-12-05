using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;

namespace Spar.PackageTests;

/// <summary>
/// A new app's packages on Windows (decisions "M4a's decide-first questions", items 3, 5 and 6, and "The MSI installs
/// per user by default"), as the packages guide (<c>docs/guide/packages.md</c>) makes them: its facts block and its WiX
/// block added to the project, one publish with <c>SparPackages=exe;msix;msi</c>, and the signing command from the
/// environment, as the guide passes it, with the certificate's password in a variable of its own that <c>cmd.exe</c>
/// expands. The command runs signtool from the build-tools package Spar restored for the MSIX, with a test certificate
/// file in a folder with a space and non-ASCII letters. The exe package is the signed executable with its SHA-256 beside it; the MSIX holds the same signed
/// executable, Spar's manifest with the project's facts, the logos and the package's signature; the MSI, built by WiX
/// from the app's own reference and taken apart again by it, holds the same executable with the project's facts and is
/// signed. Both register the link scheme and the file types <c>Program.cs</c> declares. The certificate is trusted
/// nowhere here: installing the packages happens only in Windows Sandbox.
/// </summary>
public sealed class AppPackagesTests(Consumer consumer) : IDisposable
{
    private const string App = "Ledger";
    private const string Password = "ledger-hunter2";
    private const string PasswordVariable = "LEDGER_PFX_PASSWORD";

    /// <summary>The link scheme and file types the app declares (<c>docs/app-model.md</c> 3.24), which every package registers.</summary>
    private const string Registration = """
            spar.DeepLinks(d => d.Scheme("ledger"));
            spar.FileTypes(f => f
                .Add(".ledger", "Ledger [book]", t => t.Default())
                .Add(".csv", "Comma-separated values"));

        """;

    [Fact]
    public async Task The_exe_package_is_the_signed_executable_with_its_SHA_256_beside_it()
    {
        var app = await PackagedAsync();
        var name = $"{App}-{app.Facts.Version}-x64";
        var exe = Path.Combine(app.Packages, $"{name}.exe");

        Assert.Equal([$"{name}.exe", $"{name}.exe.sha256", $"{name}.msi", $"{name}.msix"], app.PackageFiles());
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(app.PublishedExecutable)!, "Spar.Linux.pdb")), "The Windows publication carries the Linux host's symbols.");
        Assert.Equal(File.ReadAllBytes(app.PublishedExecutable), File.ReadAllBytes(exe));
        Assert.True(Contains(File.ReadAllBytes(exe), app.Certificate), "The executable's signature carries the test certificate.");

        var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(exe)));
        Assert.Equal($"{hash}  {name}.exe\n", File.ReadAllText($"{exe}.sha256"));
    }

    [Fact]
    public async Task The_MSIX_holds_the_signed_executable_the_manifest_the_logos_and_its_signature()
    {
        var app = await PackagedAsync();
        using var msix = ZipFile.OpenRead(Path.Combine(app.Packages, $"{App}-{app.Facts.Version}-x64.msix"));

        var entries = msix.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(
            ["AppxBlockMap.xml", "AppxManifest.xml", "AppxMetadata/CodeIntegrity.cat", "AppxSignature.p7x",
             "Assets/Square150x150Logo.png", "Assets/Square44x44Logo.png", "Assets/StoreLogo.png", $"{App}.exe", "[Content_Types].xml"],
            entries);
        Assert.Equal(File.ReadAllBytes(app.PublishedExecutable), Read(msix, $"{App}.exe"));
        Assert.True(Contains(Read(msix, "AppxSignature.p7x"), app.Certificate), "The package's signature carries the test certificate.");

        XNamespace foundation = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
        XNamespace uap = "http://schemas.microsoft.com/appx/manifest/uap/windows10";
        var manifest = XDocument.Parse(System.Text.Encoding.UTF8.GetString(Read(msix, "AppxManifest.xml"))).Root!;
        var identity = manifest.Element(foundation + "Identity")!;
        var properties = manifest.Element(foundation + "Properties")!;
        Assert.Equal("com.example.Ledger", (string?)identity.Attribute("Name"));
        Assert.Equal(app.Facts.Publisher, (string?)identity.Attribute("Publisher"));
        Assert.Equal($"{app.Facts.Version}.0", (string?)identity.Attribute("Version"));
        Assert.Equal(app.Facts.Name, properties.Element(foundation + "DisplayName")!.Value);
        Assert.Equal(app.Facts.Company, properties.Element(foundation + "PublisherDisplayName")!.Value);
        Assert.Equal(@"$(KnownFolder:LocalAppData)\com.example.Ledger", manifest.Descendants().Single(e => e.Name.LocalName == "ExcludedDirectory").Value);
        Assert.Equal(app.Facts.Description, (string?)manifest.Descendants(uap + "VisualElements").Single().Attribute("Description"));

        // The declared scheme and types, as makeappx accepted them: Spar's own argument and one link or path.
        XNamespace uap3 = "http://schemas.microsoft.com/appx/manifest/uap/windows10/3";
        var protocol = manifest.Descendants(uap3 + "Protocol").Single();
        Assert.Equal(("ledger", "--spar-link \"%1\""), ((string?)protocol.Attribute("Name"), (string?)protocol.Attribute("Parameters")));
        Assert.Equal(
            ["ledger .ledger Ledger [book] --spar-file \"%1\" Document", "csv .csv Comma-separated values --spar-file \"%1\" Document"],
            manifest.Descendants(uap3 + "FileTypeAssociation").Select(FileTypeLine));

        string FileTypeLine(XElement type) =>
            $"{type.Attribute("Name")?.Value} {type.Descendants(uap + "FileType").Single().Value} " +
            $"{type.Element(uap + "DisplayName")?.Value} {type.Attribute("Parameters")?.Value} {type.Attribute("MultiSelectModel")?.Value}";

        foreach (var (logo, size) in new[] { ("StoreLogo", 50), ("Square44x44Logo", 44), ("Square150x150Logo", 150) })
        {
            var png = Read(msix, $"Assets/{logo}.png");
            Assert.Equal((size, size), (ReadInt32(png, 16), ReadInt32(png, 20)));
        }
    }

    [Fact]
    public async Task The_MSI_is_a_signed_dual_purpose_package_of_the_signed_executable_with_its_facts()
    {
        var app = await PackagedAsync();
        var msi = Path.Combine(app.Packages, $"{App}-{app.Facts.Version}-x64.msi");
        Assert.True(Contains(File.ReadAllBytes(msi), app.Certificate), "The MSI's signature carries the test certificate.");

        // WiX from the app's own reference takes the package apart again: its tables as WiX source, its files exported.
        var export = Path.Combine(consumer.RunRoot, "msi-decompiled");
        var wix = Path.Combine(consumer.Environment["NUGET_PACKAGES"], "wixtoolset.sdk", app.WixVersion, "tools", "net472", "x64", "wix.exe");
        var (exit, output) = await Tool.RunAsync(consumer.RunRoot, wix, ["msi", "decompile", msi, "-x", export, "-o", Path.Combine(export, "Package.wxs")], consumer.Environment);
        Assert.True(exit == 0, output);

        XNamespace wxs = "http://wixtoolset.org/schemas/v4/wxs";
        var package = XDocument.Load(Path.Combine(export, "Package.wxs")).Root!.Element(wxs + "Package")!;
        string? Property(string id) => (string?)package.Elements(wxs + "Property").SingleOrDefault(p => (string?)p.Attribute("Id") == id)?.Attribute("Value");
        Assert.Equal(app.Facts.Name, (string?)package.Attribute("Name"));
        Assert.Equal(app.Facts.Company, (string?)package.Attribute("Manufacturer"));
        Assert.Equal(app.Facts.Version, (string?)package.Attribute("Version"));
        Assert.Equal(("2", "1"), (Property("ALLUSERS"), Property("MSIINSTALLPERUSER")));
        Assert.Equal(app.Facts.Description, Property("ARPCOMMENTS"));
        Assert.NotNull(Property("ARPPRODUCTICON"));

        var install = package.Descendants(wxs + "Directory").Single(d => (string?)d.Attribute("Id") == "INSTALLFOLDER");
        Assert.Equal(("ProgramFiles64Folder", app.Facts.Name), ((string?)install.Parent!.Attribute("Id"), (string?)install.Attribute("Name")));
        var executable = Assert.Single(install.Descendants(wxs + "File"));
        Assert.Equal($"{App}.exe", (string?)executable.Attribute("Name"));
        Assert.Equal(File.ReadAllBytes(app.PublishedExecutable), File.ReadAllBytes(Path.Combine(export, "File", (string)executable.Attribute("Id")!)));

        var shortcut = package.Descendants(wxs + "Shortcut").Single();
        Assert.Equal(("ProgramMenuFolder", app.Facts.Name), ((string?)shortcut.Attribute("Directory"), (string?)shortcut.Attribute("Name")));
        Assert.Equal("com.example.Ledger", (string?)shortcut.Element(wxs + "ShortcutProperty")!.Attribute("Value"));
        Assert.Equal("yes", (string?)package.Element(wxs + "MajorUpgrade")!.Attribute("AllowSameVersionUpgrades"));

        // The declared scheme and types under HKMU\Software\Classes, per user or per machine as the package installs.
        var values = package.Descendants(wxs + "RegistryValue").Select(RegistryLine).ToArray();
        var launch = $"\"[#{(string)executable.Attribute("Id")!}]\"";
        Assert.Contains(@"HKMU\Software\Classes\ledger|URL Protocol|", values);
        Assert.Contains($@"HKMU\Software\Classes\ledger\shell\open\command||{launch} --spar-link ""%1""", values);
        Assert.Contains(@"HKMU\Software\Classes\.ledger||com.example.Ledger.ledger", values);
        Assert.Contains(@"HKMU\Software\Classes\.csv\OpenWithProgids|com.example.Ledger.csv|", values);
        Assert.DoesNotContain(values, value => value.StartsWith(@"HKMU\Software\Classes\.csv||", StringComparison.Ordinal));
        Assert.Contains(@"HKMU\Software\Classes\com.example.Ledger.ledger||Ledger [\[]book[\]]", values);
        Assert.Contains($@"HKMU\Software\Classes\com.example.Ledger.csv\shell\open\command||{launch} --spar-file ""%1""", values);

        // WiX may write a value's key and root on the value or on a RegistryKey around it.
        static string RegistryLine(XElement value)
        {
            var root = (string?)value.Attribute("Root") ?? (string?)value.Parent!.Attribute("Root");
            var key = (string?)value.Attribute("Key") ?? (string?)value.Parent!.Attribute("Key");
            return $@"{root}\{key}|{value.Attribute("Name")?.Value}|{value.Attribute("Value")?.Value}";
        }
    }

    [Fact]
    public async Task A_wrong_package_request_fails_before_NativeAOT_with_the_property_to_fix()
    {
        var app = await PackagedAsync();

        (string[] Arguments, string Code, string Text)[] cases =
        [
            (["-p:SparPackages=msix%3Bzip"], "SPAR141", "SparPackages names 'zip', which Spar does not build."),
            (["-p:SparPackages=flatpak"], "SPAR141", "SparPackages names a Linux format (deb, rpm or flatpak), which is built on Linux"),
            (["-p:SparPackages=msix"], "SPAR143", "The MSIX package needs SparSignCommand"),
            (["-p:SparPackages=msi", "-p:SparWixLicenseAccepted=false"], "SPAR146", "The MSI package is built by WiX, whose licence, the Open Source Maintenance Fee EULA"),
            (["-p:SparPackages=exe", "-p:SparVariant=Development", "-p:SparAllowNonProductionPublish=true"], "SPAR142", "Packages and signing are for Production publications"),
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

    /// <summary>The new app with the guide's facts in its project, published once per run with both packages, signed.</summary>
    private Task<PackagedApp> PackagedAsync()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The exe and msix packages are built on Windows.");
        return consumer.OnceAsync("packages", async () =>
        {
            var root = Path.Combine(consumer.RunRoot, "Packaged Äpp");
            var (created, createOutput) = await consumer.NewAppAsync(root, "-n", App);
            Assert.True(created == 0, createOutput);
            ConsumerFiles.WriteNugetConfig(root, consumer.Feed);

            var guide = GuideSnippets.ReadPage(GuideSnippets.PackagesPage(consumer.Repository));
            var facts = PackageFacts.From(guide[GuideSnippets.PackageFacts]);
            var project = Path.Combine(root, App, $"{App}.csproj");
            File.WriteAllText(project, GuideSnippets.AddTo(File.ReadAllText(project), guide, GuideSnippets.PackageFacts, GuideSnippets.MsiWix));
            var program = Path.Combine(root, App, "Program.cs");
            File.WriteAllText(program, File.ReadAllText(program).Replace("    spar.Window(", Registration + "    spar.Window(", StringComparison.Ordinal));
            var icon = Path.Combine(root, App, facts.Icon);
            Directory.CreateDirectory(Path.GetDirectoryName(icon)!);
            File.Copy(Path.Combine(consumer.Repository, "tests", "apps", "WindowHost", "assets", "app.png"), icon);

            var pfx = Path.Combine(consumer.RunRoot, "Signing Kéys", "ledger.pfx");
            var certificate = WriteCertificate(pfx, facts.Publisher);
            var environment = new Dictionary<string, string>(consumer.Environment)
            {
                ["SparSignCommand"] = SignCommand(pfx),
                [PasswordVariable] = Password,
            };
            var (exit, output) = await Tool.RunAsync(root, "dotnet", ["publish", App, "-c", "Release", "-nologo", "-p:SparPackages=exe%3Bmsix%3Bmsi"], environment);
            Assert.True(exit == 0, output);
            Assert.DoesNotContain(Password, output, StringComparison.Ordinal);

            var wixVersion = (string)XElement.Parse($"<Project>{guide[GuideSnippets.MsiWix]}</Project>").Descendants("PackageReference").Single().Attribute("Version")!;
            var packaged = new PackagedApp(root, certificate, facts, wixVersion);
            var name = Path.Combine(packaged.Packages, $"{App}-{facts.Version}-x64");
            consumer.Measure(string.Create(CultureInfo.InvariantCulture,
                $"packages: exe {new FileInfo($"{name}.exe").Length:N0} B, msix {new FileInfo($"{name}.msix").Length:N0} B, msi {new FileInfo($"{name}.msi").Length:N0} B"));
            return packaged;
        });
    }

    /// <summary>
    /// signtool from the package Spar restores for the MSIX, in the run's own package folder; the password in its own
    /// variable, as the guide's command has it.
    /// </summary>
    private string SignCommand(string pfx)
    {
        var version = consumer.PackageVersion("Microsoft.Windows.SDK.BuildTools");
        var sdk = string.Join('.', version.Split('.').Take(3)) + ".0";
        var signtool = Path.Combine(consumer.Environment["NUGET_PACKAGES"], "microsoft.windows.sdk.buildtools", version, "bin", sdk, "x64", "signtool.exe");
        return $"\"{signtool}\" sign /fd SHA256 /f \"{pfx}\" /p %{PasswordVariable}% {{file}}";
    }

    /// <summary>A self-signed code-signing certificate with the package's publisher as subject; its DER bytes.</summary>
    private static byte[] WriteCertificate(string pfx, string subject)
    {
        using var key = RSA.Create(3072);
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.3")], false));
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(7));

        Directory.CreateDirectory(Path.GetDirectoryName(pfx)!);
        File.WriteAllBytes(pfx, certificate.Export(X509ContentType.Pfx, Password));
        return certificate.RawData;
    }

    private static byte[] Read(ZipArchive archive, string name)
    {
        using var stream = archive.GetEntry(name)!.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private static int ReadInt32(byte[] bytes, int offset) => System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(offset));

    private static bool Contains(byte[] haystack, byte[] needle) => haystack.AsSpan().IndexOf(needle) >= 0;

    /// <summary>The facts the guide's block sets, read from the block itself.</summary>
    internal sealed record PackageFacts(string Version, string Name, string Icon, string Company, string Description, string Publisher)
    {
        public static PackageFacts From(string block)
        {
            var group = XElement.Parse(block);
            string Value(string property) => group.Element(property)?.Value ?? throw new InvalidOperationException($"The guide's block has no {property}.");
            return new(Value("Version"), Value("SparAppName"), Value("SparAppIcon"), Value("Company"), Value("Description"), Value("SparMsixPublisher"));
        }
    }

    private sealed class PackagedApp(string root, byte[] certificate, PackageFacts facts, string wixVersion)
    {
        public string Root { get; } = root;

        public byte[] Certificate { get; } = certificate;

        public PackageFacts Facts { get; } = facts;

        /// <summary>The WiX version the guide's block references.</summary>
        public string WixVersion { get; } = wixVersion;

        public string Packages => Path.Combine(Root, App, "bin", "Production", "packages");

        public string PublishedExecutable => Directory.GetFiles(Path.Combine(Root, App, "bin", "Production"), $"{App}.exe", SearchOption.AllDirectories)
            .Single(file => Path.GetFileName(Path.GetDirectoryName(file)) == "publish");

        public IReadOnlyList<string> PackageFiles() =>
            [.. Directory.EnumerateFiles(Packages).Select(Path.GetFileName).Order(StringComparer.Ordinal)!];
    }
}

/// <summary>
/// An MSI asked of the main consumer, whose project has no WiX: Spar brings in none (decision "The MSI needs the app's
/// own WiX"), so the publish fails before NativeAOT and says how to add it and that its licence is the owner's.
/// </summary>
[Collection(Consumer.MainCollection)]
public sealed class MsiWithoutWixTests(Consumer consumer) : IDisposable
{
    [Fact]
    public async Task An_MSI_without_the_app_s_own_WiX_reference_fails_with_SPAR146()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The MSI is built on Windows.");

        var (exit, output) = await consumer.DotnetAsync(Consumer.App, "publish", "-c", "Release", "-nologo", "-p:SparPackages=msi");

        Assert.True(exit != 0, output);
        Assert.Contains("error SPAR146: The MSI package is built by WiX, which Spar does not bring in", output, StringComparison.Ordinal);
        Assert.Contains("OSMFEULA.txt", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Generating native code", output, StringComparison.Ordinal);
    }

    public void Dispose() => consumer.Report(TestContext.Current.TestState?.Result == TestResult.Passed);
}
