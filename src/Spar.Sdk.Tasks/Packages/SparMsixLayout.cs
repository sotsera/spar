using Microsoft.Build.Framework;
using Spar.Sdk.Tasks.Icons;
using MSBuildTask = Microsoft.Build.Utilities.Task;

namespace Spar.Sdk.Tasks.Packages;

/// <summary>
/// The folder makeappx packs into the app's MSIX (decision "M4a's decide-first questions", items 2 and 3): the
/// published files without debug symbols, <c>AppxManifest.xml</c> (<see cref="MsixManifest"/>) and the logos made from
/// <c>SparAppIcon</c>. A fact the package needs that is missing or unusable fails with SPAR143 naming its property. The
/// folder is the task's own: it is emptied first, so no file of an earlier publish is packed.
/// </summary>
[MSBuildMultiThreadableTask]
public sealed class SparMsixLayout : MSBuildTask, IMultiThreadableTask
{
    private static readonly string[] SymbolExtensions = [".pdb", ".dbg"];

    public SparMsixLayout()
        : this(TaskEnvironment.Fallback)
    {
    }

    public SparMsixLayout(TaskEnvironment environment)
    {
        TaskEnvironment = environment;
    }

    public TaskEnvironment TaskEnvironment { get; set; }

    /// <summary>The publication: the signed executable and anything published beside it.</summary>
    [Required]
    public string PublishDirectory { get; set; } = "";

    /// <summary>The folder to lay the package out in, under the app's <c>obj/</c>.</summary>
    [Required]
    public string StagingDirectory { get; set; } = "";

    /// <summary>The executable's file name in the publication.</summary>
    [Required]
    public string Executable { get; set; } = "";

    /// <summary><c>SparAppIcon</c>, relative to the project.</summary>
    public string Icon { get; set; } = "";

    public string AppId { get; set; } = "";

    public string AppName { get; set; } = "";

    /// <summary><c>SparMsixPublisher</c>: the signing certificate's subject.</summary>
    public string Publisher { get; set; } = "";

    /// <summary><c>Company</c> as the project set it; empty when the project left it to the .NET SDK's default.</summary>
    public string Company { get; set; } = "";

    /// <summary><c>Description</c> as the project set it.</summary>
    public string Description { get; set; } = "";

    public string FileVersion { get; set; } = "";

    public string RuntimeIdentifier { get; set; } = "";

    /// <summary>The link schemes and file types the client step read from <c>Program.cs</c> (<see cref="RegistrationFacts"/>).</summary>
    public string RegistrationFile { get; set; } = "";

    public override bool Execute()
    {
        var facts = Facts();
        var image = Image();
        if (facts is null || image is null)
        {
            return false;
        }

        var publish = TaskEnvironment.GetAbsolutePath(PublishDirectory);
        var staging = TaskEnvironment.GetAbsolutePath(StagingDirectory);
        if (!File.Exists(new AbsolutePath(Executable, publish)))
        {
            Log.LogError("Spar.App", "SPAR143", null, null, 0, 0, 0, 0, "The MSIX package has no executable to pack: {0} is not in {1}.", Executable, publish.Value);
            return false;
        }

        if (Directory.Exists(staging))
        {
            Directory.Delete(staging, recursive: true);
        }

        var files = CopyPublication(publish, staging);
        foreach (var (file, size) in MsixManifest.Logos)
        {
            var logo = new AbsolutePath(file, staging);
            Directory.CreateDirectory(new AbsolutePath(Path.GetDirectoryName(logo.Value)!));
            File.WriteAllBytes(logo, PngWriter.Write(ImageScaler.Shrink(image, size, size)));
        }

        File.WriteAllBytes(new AbsolutePath("AppxManifest.xml", staging), MsixManifest.Write(facts));
        Log.LogMessage(MessageImportance.Normal, "Spar: MSIX layout of {0} {1} ({2}, {3}) in {4}: {5} published files, {6} logos.",
            facts.AppId, facts.Version, facts.Publisher, facts.Architecture, staging.Value, files, MsixManifest.Logos.Length);
        return true;
    }

    /// <summary>The manifest's facts, each checked; null after logging every problem found.</summary>
    private MsixFacts? Facts()
    {
        var problems = 0;
        string? Require(string value, string property, string why)
        {
            if (value.Trim().Length > 0)
            {
                return value.Trim();
            }

            Missing(property, why);
            problems++;
            return null;
        }

        var company = Require(Company, "Company", "the publisher's name people see in the installer and in Settings");
        var description = Require(Description, "Description", "the app's description the package shows");
        var appName = Require(AppName, "SparAppName", "the name people see");
        var publisher = Require(Publisher, "SparMsixPublisher", "the subject of the certificate that signs the package, such as CN=Contoso, O=Contoso, C=US");
        if (publisher is not null && !MsixManifest.IsPublisher(publisher))
        {
            Invalid("SparMsixPublisher", publisher, "is not a certificate subject: write the subject of the certificate that signs the package, starting with CN=, such as CN=Contoso, O=Contoso, C=US");
            problems++;
        }

        var name = MsixManifest.PackageName(AppId);
        if (name is null)
        {
            Invalid("SparAppId", AppId, "is longer than an MSIX package name may be (50 characters, underscores counted as hyphens)");
            problems++;
        }

        var version = MsixManifest.PackageVersion(FileVersion);
        if (version is null)
        {
            Invalid("FileVersion", FileVersion, "is not an MSIX version: up to four numbers of at most 65535, such as 1.4.0.0 (by default the version's numbers and 0); set FileVersion to one");
            problems++;
        }

        var architecture = RuntimeIdentifier switch
        {
            "win-x64" => "x64",
            "win-arm64" => "arm64",
            _ => null,
        };
        if (architecture is null)
        {
            Invalid("RuntimeIdentifier", RuntimeIdentifier, "is not one MSIX is built for: use win-x64 or win-arm64");
            problems++;
        }

        var registration = RegistrationFacts.Load(TaskEnvironment, RegistrationFile, Log, "SPAR143");
        return problems > 0 || registration is null
            ? null
            : new MsixFacts(AppId, appName!, publisher!, company!, description!, version!, architecture!, Executable, registration);
    }

    /// <summary>The app's icon, which <c>SparAppIcon</c> already checked when the executable was built.</summary>
    private RgbaImage? Image()
    {
        if (Icon.Trim().Length == 0)
        {
            Missing("SparAppIcon", "the square PNG of at least 256 px Spar makes the package's logos from");
            return null;
        }

        var path = TaskEnvironment.GetAbsolutePath(Icon);
        try
        {
            return PngReader.Read(File.ReadAllBytes(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PngFormatException)
        {
            Invalid("SparAppIcon", Icon, $"cannot be read: {exception.Message}");
            return null;
        }
    }

    /// <summary>Every published file but the debug symbols, in the same folders.</summary>
    private static int CopyPublication(AbsolutePath publish, AbsolutePath staging)
    {
        var count = 0;
        foreach (var file in Directory.EnumerateFiles(publish, "*", SearchOption.AllDirectories))
        {
            if (SymbolExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var target = new AbsolutePath(Path.GetRelativePath(publish, file), staging);
            Directory.CreateDirectory(new AbsolutePath(Path.GetDirectoryName(target.Value)!));
            File.Copy(new AbsolutePath(file), target);
            count++;
        }

        return count;
    }

    private void Missing(string property, string why) =>
        Log.LogError("Spar.App", "SPAR143", null, null, 0, 0, 0, 0, "The MSIX package needs {0}, {1}: set it in the app's project.", property, why);

    private void Invalid(string property, string value, string why) =>
        Log.LogError("Spar.App", "SPAR143", null, null, 0, 0, 0, 0, "{0} '{1}' {2}.", property, value, why);
}
