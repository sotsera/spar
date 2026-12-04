using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

namespace Spar.SandboxTests;

/// <summary>
/// The Notebook's Windows packages for the install job (samples/Notebook.EndToEndTests/Sandbox/InstallTests.cs): the
/// sample published by the SDK at 1.0.0 and at its own version, 2.0.0, as <c>exe;msix;msi</c>, each signed by signtool
/// from the build tools Spar restores with a test certificate made here. The packages and the certificate's public part
/// go into the Notebook payload's <c>notebook-packages/</c>; the key stays on the host, under the run's folder, and is
/// deleted once both versions are signed. The guest trusts the certificate; the host never does.
/// </summary>
internal static partial class NotebookPackages
{
    public const string Folder = "notebook-packages";
    private const string PasswordVariable = "SPAR_NOTEBOOK_SIGNING_PASSWORD";

    public static readonly string[] Versions = ["1.0.0", "2.0.0"];

    /// <summary>Publishes both versions into <paramref name="payload"/>'s package folder; the times, for the summary.</summary>
    public static async Task<string> PrepareAsync(string payload, string runFolder, CancellationToken cancellationToken)
    {
        var repository = Repository();
        var target = Path.Combine(payload, Folder);
        if (Directory.Exists(target))
        {
            Directory.Delete(target, recursive: true);
        }

        Directory.CreateDirectory(target);
        var signing = Path.Combine(runFolder, "signing");
        var pfx = Path.Combine(signing, "notebook.pfx");
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        await File.WriteAllBytesAsync(Path.Combine(target, "notebook.cer"), WriteCertificate(pfx, password), cancellationToken);

        var notes = new List<string>();
        try
        {
            foreach (var version in Versions)
            {
                var clock = Stopwatch.StartNew();
                await PublishAsync(repository, version, pfx, password, cancellationToken);
                var packages = Path.Combine(repository, "samples", "Notebook", "bin", "Production", "packages");
                var folder = Directory.CreateDirectory(Path.Combine(target, version)).FullName;
                foreach (var format in new[] { "exe", "msix", "msi" })
                {
                    var name = $"Notebook-{version}-x64.{format}";
                    File.Copy(Path.Combine(packages, name), Path.Combine(folder, name));
                    notes.Add($"{name} {new FileInfo(Path.Combine(folder, name)).Length:N0} B");
                }

                notes.Add($"{version} published in {clock.Elapsed.TotalSeconds:0.0} s");
            }
        }
        finally
        {
            Directory.Delete(signing, recursive: true);
        }

        return string.Join("; ", notes);
    }

    /// <summary>
    /// <c>dotnet publish</c> of the sample with the packages; the signing command and the formats come through the
    /// environment, which MSBuild reads as properties, so the command's quotes need no escaping on the command line. The
    /// project's own <c>Version</c> is 2.0.0, so the last publish leaves the sample's Production build at its own version.
    /// </summary>
    private static async Task PublishAsync(string repository, string version, string pfx, string password, CancellationToken cancellationToken)
    {
        var project = Path.Combine(repository, "samples", "Notebook", "Notebook.csproj");
        List<string> arguments = ["publish", project, "-c", "Release", "-nologo", "-nr:false"];
        if (version != "2.0.0")
        {
            arguments.Add($"-p:Version={version}");
        }

        var start = new ProcessStartInfo("dotnet", arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = repository,
        };
        start.Environment["SparPackages"] = "exe;msix;msi";
        start.Environment["SparSignCommand"] = $"\"{SignTool()}\" sign /fd SHA256 /f \"{pfx}\" /p %{PasswordVariable}% {{file}}";
        start.Environment[PasswordVariable] = password;
        start.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "false";

        var result = await Process.RunAndCaptureTextAsync(start, cancellationToken);
        if (result.ExitStatus.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Publishing the Notebook {version} with its packages failed (exit {result.ExitStatus.ExitCode}):\n{result.StandardOutput}\n{result.StandardError}");
        }
    }

    /// <summary>signtool from the Microsoft.Windows.SDK.BuildTools package the MSIX publish restores, at the pinned version.</summary>
    private static string SignTool()
    {
        var props = File.ReadAllText(Path.Combine(Repository(), "Directory.Packages.props"));
        var version = BuildToolsVersion().Match(props).Groups[1].Value;
        var sdk = string.Join('.', version.Split('.').Take(3)) + ".0";
        var packages = Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } folder
            ? folder
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        return Path.Combine(packages, "microsoft.windows.sdk.buildtools", version, "bin", sdk, "x64", "signtool.exe");
    }

    /// <summary>A self-signed code-signing certificate whose subject is the sample's SparMsixPublisher; its DER bytes.</summary>
    private static byte[] WriteCertificate(string pfx, string password)
    {
        using var key = RSA.Create(3072);
        var request = new CertificateRequest("CN=Spar Samples", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.3")], false));
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(7));

        Directory.CreateDirectory(Path.GetDirectoryName(pfx)!);
        File.WriteAllBytes(pfx, certificate.Export(X509ContentType.Pfx, password));
        return certificate.RawData;
    }

    private static string Repository()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Spar.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The Notebook's packages are published from Spar's source tree, which holds this test.");
    }

    [GeneratedRegex("""Include="Microsoft\.Windows\.SDK\.BuildTools" Version="([0-9.]+)" """)]
    private static partial Regex BuildToolsVersion();
}
