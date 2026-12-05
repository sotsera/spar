using Microsoft.Build.Framework;
using MSBuildTask = Microsoft.Build.Utilities.Task;

namespace Spar.Sdk.Tasks.Packages;

/// <summary>
/// The WiX source and project for the app's MSI (<see cref="MsiSource"/>), written into the staging folder under the
/// app's <c>obj/</c> only when they change, so WiX's own incremental build can skip an unchanged package. The files
/// are the published ones without debug symbols, taken from where they were published. A fact the package needs that
/// is missing or unusable fails with SPAR146 naming its property.
/// </summary>
[MSBuildMultiThreadableTask]
public sealed class SparMsiSource : MSBuildTask, IMultiThreadableTask
{
    private static readonly string[] SymbolExtensions = [".pdb", ".dbg"];

    public SparMsiSource()
        : this(TaskEnvironment.Fallback)
    {
    }

    public SparMsiSource(TaskEnvironment environment)
    {
        TaskEnvironment = environment;
    }

    public TaskEnvironment TaskEnvironment { get; set; }

    /// <summary>The publication: the signed executable and anything published beside it.</summary>
    [Required]
    public string PublishDirectory { get; set; } = "";

    /// <summary>The folder for the source, the project and WiX's own output, under the app's <c>obj/</c>.</summary>
    [Required]
    public string StagingDirectory { get; set; } = "";

    /// <summary>The restored <c>WixToolset.Sdk</c> package's folder.</summary>
    [Required]
    public string WixSdk { get; set; } = "";

    /// <summary>The package's file name without its extension.</summary>
    [Required]
    public string OutputName { get; set; } = "";

    /// <summary>The executable's file name in the publication.</summary>
    [Required]
    public string Executable { get; set; } = "";

    /// <summary>The <c>.ico</c> the build made from <c>SparAppIcon</c>; empty when the app has none.</summary>
    public string IconFile { get; set; } = "";

    public string AppId { get; set; } = "";

    public string AppName { get; set; } = "";

    /// <summary><c>Company</c> as the project set it; empty when the project left it to the .NET SDK's default.</summary>
    public string Company { get; set; } = "";

    /// <summary><c>Description</c> as the project set it; optional.</summary>
    public string Description { get; set; } = "";

    public string FileVersion { get; set; } = "";

    public string RuntimeIdentifier { get; set; } = "";

    /// <summary>The link schemes and file types the client step read from <c>Program.cs</c> (<see cref="RegistrationFacts"/>).</summary>
    public string RegistrationFile { get; set; } = "";

    /// <summary>The project WiX builds.</summary>
    [Output]
    public string Project { get; set; } = "";

    /// <summary>The package the project builds.</summary>
    [Output]
    public string Package { get; set; } = "";

    public override bool Execute()
    {
        var publish = TaskEnvironment.GetAbsolutePath(PublishDirectory);
        var staging = TaskEnvironment.GetAbsolutePath(StagingDirectory);
        if (!File.Exists(new AbsolutePath(Executable, publish)))
        {
            Log.LogError("Spar.App", "SPAR146", null, null, 0, 0, 0, 0, "The MSI package has no executable to pack: {0} is not in {1}.", Executable, publish.Value);
            return false;
        }

        var facts = Facts(publish);
        if (facts is null)
        {
            return false;
        }

        // The notifications' icon: the 256 px PNG of the app's .ico, beside the executable once installed.
        var iconWritten = false;
        if (facts.Registration.Notifications && facts.Icon.Length > 0
            && Icons.IconFile.LargestPng(File.ReadAllBytes(TaskEnvironment.GetAbsolutePath(facts.Icon))) is { } png)
        {
            var path = new AbsolutePath(MsiSource.NotificationIconFile, staging);
            iconWritten = WriteIfChanged(path, png);
            facts = facts with { NotificationIcon = path.Value };
        }

        var wixSdk = TaskEnvironment.GetAbsolutePath(WixSdk);
        var project = new AbsolutePath(MsiSource.ProjectFile, staging);
        var sourceWritten = WriteIfChanged(new AbsolutePath(MsiSource.SourceFile, staging), MsiSource.WriteSource(facts));
        var projectWritten = WriteIfChanged(project, MsiSource.WriteProject(wixSdk.Value, OutputName, facts.Architecture));

        Project = project.Value;
        Package = new AbsolutePath(Path.Combine("bin", OutputName + ".msi"), staging).Value;
        Log.LogMessage(MessageImportance.Normal, "Spar: MSI source of {0} {1} ({2}, {3}) in {4}: {5} published files; {6}.",
            facts.AppId, facts.Version, facts.Manufacturer, facts.Architecture, staging.Value, facts.Files.Count,
            sourceWritten || projectWritten || iconWritten ? "written" : "unchanged");
        return true;
    }

    /// <summary>The package's facts, each checked; null after logging every problem found.</summary>
    private MsiFacts? Facts(AbsolutePath publish)
    {
        var problems = 0;

        var company = Company.Trim();
        if (company.Length == 0)
        {
            Log.LogError("Spar.App", "SPAR146", null, null, 0, 0, 0, 0,
                "The MSI package needs Company, the publisher's name people see in the installer and in Settings: set it in the app's project.");
            problems++;
        }

        var name = AppName.Trim();
        if (!MsiSource.IsFolderName(name))
        {
            Invalid("SparAppName", AppName, "cannot name the install folder: write a name without < > : \" / \\ | ? *, not ending in a dot or a space");
            problems++;
        }

        var version = MsiSource.ProductVersion(FileVersion);
        if (version is null)
        {
            Invalid("FileVersion", FileVersion, "is not an MSI version: up to four numbers, the first two at most 255 and the third at most 65535, such as 1.4.0 (by default the version's numbers); set FileVersion or Version to one");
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
            Invalid("RuntimeIdentifier", RuntimeIdentifier, "is not one the MSI is built for: use win-x64 or win-arm64");
            problems++;
        }

        var icon = IconFile.Trim().Length > 0 ? TaskEnvironment.GetAbsolutePath(IconFile).Value : "";
        var registration = RegistrationFacts.Load(TaskEnvironment, RegistrationFile, Log, "SPAR146");
        return problems > 0 || registration is null
            ? null
            : new MsiFacts(AppId, name, company, Description.Trim(), version!, architecture!, Executable, publish.Value, PublishedFiles(publish), icon, registration);
    }

    /// <summary>Every published file but the debug symbols, relative to the publication, in ordinal order.</summary>
    private static List<string> PublishedFiles(AbsolutePath publish)
    {
        var files = new List<string>();
        foreach (var file in Directory.EnumerateFiles(publish, "*", SearchOption.AllDirectories))
        {
            if (!SymbolExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            {
                files.Add(Path.GetRelativePath(publish, file));
            }
        }

        files.Sort(StringComparer.Ordinal);
        return files;
    }

    private static bool WriteIfChanged(AbsolutePath path, byte[] bytes)
    {
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
        {
            return false;
        }

        Directory.CreateDirectory(new AbsolutePath(Path.GetDirectoryName(path.Value)!));
        File.WriteAllBytes(path, bytes);
        return true;
    }

    private void Invalid(string property, string value, string why) =>
        Log.LogError("Spar.App", "SPAR146", null, null, 0, 0, 0, 0, "{0} '{1}' {2}.", property, value, why);
}
