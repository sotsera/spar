using Microsoft.Build.Framework;
using Spar.Sdk.Tasks.Icons;
using MSBuildTask = Microsoft.Build.Utilities.Task;

namespace Spar.Sdk.Tasks.Packages;

/// <summary>
/// The tree dpkg-deb and rpmbuild pack into the app's deb and rpm (<see cref="LinuxPackage"/>): <c>root/usr/…</c> with
/// the published files but the debug symbols under <c>/usr/lib/&lt;app id&gt;/</c>, the desktop file and the icons made
/// from <c>SparAppIcon</c>, with <c>root/DEBIAN/control</c> beside it, and the rpm's spec, which copies <c>root/usr</c>.
/// Modes are set as the packages install them (<see cref="LinuxTree"/>). A fact the packages need that is missing or
/// unusable fails with SPAR147 naming its property. The tree is the task's own: it is emptied first, so no file of an
/// earlier publish is packed.
/// </summary>
[MSBuildMultiThreadableTask]
public sealed class SparLinuxLayout : MSBuildTask, IMultiThreadableTask
{
    private const string Code = "SPAR147";

    public SparLinuxLayout()
        : this(TaskEnvironment.Fallback)
    {
    }

    public SparLinuxLayout(TaskEnvironment environment)
    {
        TaskEnvironment = environment;
    }

    public TaskEnvironment TaskEnvironment { get; set; }

    /// <summary>The publication: the executable and anything published beside it.</summary>
    [Required]
    public string PublishDirectory { get; set; } = "";

    /// <summary>The folder to lay the packages out in, under the app's <c>obj/</c>.</summary>
    [Required]
    public string StagingDirectory { get; set; } = "";

    /// <summary>The executable's file name in the publication.</summary>
    [Required]
    public string Executable { get; set; } = "";

    /// <summary><c>SparAppIcon</c>, relative to the project; optional.</summary>
    public string Icon { get; set; } = "";

    public string AppId { get; set; } = "";

    public string AppName { get; set; } = "";

    /// <summary><c>Company</c> as the project set it; empty when the project left it to the .NET SDK's default.</summary>
    public string Company { get; set; } = "";

    /// <summary><c>Description</c> as the project set it; optional.</summary>
    public string Description { get; set; } = "";

    /// <summary>The project's <c>Version</c>.</summary>
    public string Version { get; set; } = "";

    /// <summary><c>PackageLicenseExpression</c>, an SPDX expression; the rpm says NOASSERTION without it.</summary>
    public string License { get; set; } = "";

    /// <summary><c>SparAppCategories</c>: the desktop file's menu categories, separated by semicolons.</summary>
    public string Categories { get; set; } = "";

    public string RuntimeIdentifier { get; set; } = "";

    /// <summary>The link schemes and file types the client step read from <c>Program.cs</c> (<see cref="RegistrationFacts"/>).</summary>
    public string RegistrationFile { get; set; } = "";

    /// <summary>The staged tree dpkg-deb builds, with <c>DEBIAN/control</c> in it.</summary>
    [Output]
    public string Root { get; set; } = "";

    /// <summary>The rpm's spec.</summary>
    [Output]
    public string Spec { get; set; } = "";

    public override bool Execute()
    {
        var publish = TaskEnvironment.GetAbsolutePath(PublishDirectory);
        var staging = TaskEnvironment.GetAbsolutePath(StagingDirectory);
        if (!File.Exists(new AbsolutePath(Executable, publish)))
        {
            Log.LogError("Spar.App", Code, null, null, 0, 0, 0, 0, "The Linux packages have no executable to pack: {0} is not in {1}.", Executable, publish.Value);
            return false;
        }

        var image = LinuxPackage.ReadIcon(Icon, TaskEnvironment, Invalid, out var iconFailed);
        var facts = Facts(image is not null);
        if (facts is null || iconFailed)
        {
            return false;
        }

        var root = new AbsolutePath("root", staging);
        LinuxTree.Clear(root);

        var installed = new List<string> { LinuxPackage.InstallFolder(facts.AppId), LinuxPackage.DesktopFile(facts.AppId) };
        var bytes = LinuxTree.CopyPublication(publish, LinuxTree.Under(root, LinuxPackage.InstallFolder(facts.AppId)), facts.Executable);
        var exec = LinuxPackage.ExecArgument(LinuxPackage.InstallFolder(facts.AppId) + "/" + facts.Executable);
        var desktop = LinuxPackage.WriteDesktopFile(facts.AppId, facts.Name, facts.Description, exec, facts.HasIcon, facts.Categories,
            LinuxRegistration.DesktopMimeTypes(facts.AppId, facts.Registration));
        bytes += LinuxTree.WriteFile(LinuxTree.Under(root, LinuxPackage.DesktopFile(facts.AppId)), desktop);
        if (LinuxRegistration.WriteMimeInfo(facts.AppId, facts.Registration, facts.HasIcon) is { } mimeInfo)
        {
            var mimeFile = LinuxRegistration.MimeInfoFile("/usr", facts.AppId);
            bytes += LinuxTree.WriteFile(LinuxTree.Under(root, mimeFile), mimeInfo);
            installed.Add(mimeFile);
        }

        if (image is not null)
        {
            foreach (var size in LinuxPackage.IconSizes.Where(size => size <= image.Width))
            {
                var icon = LinuxPackage.IconFile(facts.AppId, size);
                bytes += LinuxTree.WriteFile(LinuxTree.Under(root, icon), PngWriter.Write(ImageScaler.Shrink(image, size, size)));
                installed.Add(icon);
            }
        }

        LinuxTree.WriteFile(LinuxTree.Under(root, "/DEBIAN/control"), LinuxPackage.WriteControl(facts, bytes));
        LinuxTree.SetFolderModes(root);

        var spec = new AbsolutePath(LinuxPackage.SpecFile, staging);
        LinuxTree.WriteFile(spec, LinuxPackage.WriteSpec(facts, root.Value, installed));

        Root = root.Value;
        Spec = spec.Value;
        Log.LogMessage(MessageImportance.Normal, "Spar: Linux layout of {0} {1} ({2}, {3}) in {4}: {5} KiB installed, {6}.",
            facts.PackageName, facts.Version, facts.Maintainer, facts.DebArchitecture, staging.Value, bytes,
            image is null ? "no icon" : "the icon in hicolor");
        return true;
    }

    /// <summary>The packages' facts, each checked; null after logging every problem found.</summary>
    private LinuxFacts? Facts(bool hasIcon)
    {
        var problems = 0;

        var company = Company.Trim();
        if (company.Length == 0)
        {
            Log.LogError("Spar.App", Code, null, null, 0, 0, 0, 0,
                "The Linux packages need Company, the publisher people see as the deb's maintainer and the rpm's vendor: set it in the app's project.");
            problems++;
        }

        var name = AppName.Trim();
        if (name.Length == 0)
        {
            Log.LogError("Spar.App", Code, null, null, 0, 0, 0, 0,
                "The Linux packages need SparAppName, the name people see in the applications menu: set it in the app's project.");
            problems++;
        }

        var packageName = LinuxPackage.PackageName(AppId);
        if (packageName is null)
        {
            Invalid("SparAppId", AppId, "cannot name a deb or an rpm, whose names start with a letter or a digit: start the app id with a letter");
            problems++;
        }

        var version = LinuxPackage.PackageVersion(Version);
        if (version is null)
        {
            Invalid("Version", Version, "is not a package version: start it with a digit and use letters, digits and . + - only, such as 1.4.0 or 1.4.0-preview.1");
            problems++;
        }

        var architectures = LinuxPackage.Architectures(RuntimeIdentifier);
        if (architectures is null)
        {
            Invalid("RuntimeIdentifier", RuntimeIdentifier, "is not one the Linux packages are built for: use linux-x64 or linux-arm64");
            problems++;
        }

        var categories = LinuxPackage.Categories(Categories);
        if (categories is null)
        {
            Invalid("SparAppCategories", Categories, LinuxPackage.CategoriesProblem);
            problems++;
        }

        var license = License.Trim().Length > 0 ? License.Trim() : "NOASSERTION";
        var registration = RegistrationFacts.Load(TaskEnvironment, RegistrationFile, Log, Code);
        return problems > 0 || registration is null
            ? null
            : new LinuxFacts(AppId.Trim(), packageName!, name, company, Description.Trim(), version!, license,
                architectures!.Value.Deb, architectures.Value.Rpm, Executable, hasIcon, categories!, registration);
    }

    private void Invalid(string property, string value, string why) =>
        Log.LogError("Spar.App", Code, null, null, 0, 0, 0, 0, "{0} '{1}' {2}.", property, value, why);
}
