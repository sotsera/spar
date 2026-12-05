using Microsoft.Build.Framework;
using Spar.Sdk.Tasks.Icons;
using MSBuildTask = Microsoft.Build.Utilities.Task;

namespace Spar.Sdk.Tasks.Packages;

/// <summary>
/// What flatpak-builder builds the app's Flatpak from (<see cref="FlatpakPackage"/>): the manifest, and beside it
/// <c>files/</c>, the tree its module copies into <c>/app</c>: the published files but the debug symbols under
/// <c>lib/&lt;app id&gt;/</c>, the desktop file, the metainfo file and the icons made from <c>SparAppIcon</c>. A fact the
/// Flatpak needs that is missing or unusable fails with SPAR148 naming its property. The tree is the task's own: it is
/// emptied first, so no file of an earlier publish is packed.
/// </summary>
[MSBuildMultiThreadableTask]
public sealed class SparFlatpakLayout : MSBuildTask, IMultiThreadableTask
{
    private const string Code = "SPAR148";

    public SparFlatpakLayout()
        : this(TaskEnvironment.Fallback)
    {
    }

    public SparFlatpakLayout(TaskEnvironment environment)
    {
        TaskEnvironment = environment;
    }

    public TaskEnvironment TaskEnvironment { get; set; }

    /// <summary>The publication: the executable and anything published beside it.</summary>
    [Required]
    public string PublishDirectory { get; set; } = "";

    /// <summary>The folder to lay the Flatpak out in, under the app's <c>obj/</c>.</summary>
    [Required]
    public string StagingDirectory { get; set; } = "";

    /// <summary>The executable's file name in the publication.</summary>
    [Required]
    public string Executable { get; set; } = "";

    /// <summary><c>SparAppIcon</c>, relative to the project; optional.</summary>
    public string Icon { get; set; } = "";

    public string AppId { get; set; } = "";

    public string AppName { get; set; } = "";

    /// <summary><c>Company</c> as the project set it, the metainfo's developer; optional.</summary>
    public string Company { get; set; } = "";

    /// <summary><c>Description</c> as the project set it; optional.</summary>
    public string Description { get; set; } = "";

    /// <summary>The project's <c>Version</c>, the metainfo's release.</summary>
    public string Version { get; set; } = "";

    /// <summary><c>PackageLicenseExpression</c>, the metainfo's project licence; optional.</summary>
    public string License { get; set; } = "";

    /// <summary><c>SparAppCategories</c>: the desktop file's menu categories, separated by semicolons.</summary>
    public string Categories { get; set; } = "";

    /// <summary><c>SparFlatpakRuntimeVersion</c>: the GNOME runtime's branch.</summary>
    public string RuntimeVersion { get; set; } = "";

    /// <summary><c>SparFlatpakPermissions</c>: the app's own finish arguments, separated by semicolons.</summary>
    public string Permissions { get; set; } = "";

    public string RuntimeIdentifier { get; set; } = "";

    /// <summary>The link schemes and file types the client step read from <c>Program.cs</c> (<see cref="RegistrationFacts"/>).</summary>
    public string RegistrationFile { get; set; } = "";

    /// <summary>The manifest flatpak-builder builds.</summary>
    [Output]
    public string Manifest { get; set; } = "";

    /// <summary>Flatpak's name for the architecture: <c>x86_64</c> or <c>aarch64</c>.</summary>
    [Output]
    public string Architecture { get; set; } = "";

    public override bool Execute()
    {
        var publish = TaskEnvironment.GetAbsolutePath(PublishDirectory);
        var staging = TaskEnvironment.GetAbsolutePath(StagingDirectory);
        if (!File.Exists(new AbsolutePath(Executable, publish)))
        {
            Log.LogError("Spar.App", Code, null, null, 0, 0, 0, 0, "The Flatpak has no executable to pack: {0} is not in {1}.", Executable, publish.Value);
            return false;
        }

        var image = LinuxPackage.ReadIcon(Icon, TaskEnvironment, Invalid, out var iconFailed);
        var facts = Facts(image is not null);
        if (facts is null || iconFailed)
        {
            return false;
        }

        // The tree mirrors /app: lib/<app id>/ and share/.
        var files = new AbsolutePath(FlatpakPackage.FilesFolder, staging);
        LinuxTree.Clear(files);

        var bytes = LinuxTree.CopyPublication(publish, LinuxTree.Under(files, $"/lib/{facts.AppId}"), facts.Executable);
        var desktop = LinuxPackage.WriteDesktopFile(facts.AppId, facts.Name, facts.Description, LinuxPackage.ExecArgument(facts.Executable), facts.HasIcon, facts.Categories,
            LinuxRegistration.DesktopMimeTypes(facts.AppId, facts.Registration));
        bytes += LinuxTree.WriteFile(LinuxTree.Under(files, $"/share/applications/{facts.AppId}.desktop"), desktop);
        if (LinuxRegistration.WriteMimeInfo(facts.AppId, facts.Registration, facts.HasIcon) is { } mimeInfo)
        {
            bytes += LinuxTree.WriteFile(LinuxTree.Under(files, LinuxRegistration.MimeInfoFile("", facts.AppId)), mimeInfo);
        }

        var metainfo = FlatpakPackage.WriteMetainfo(facts, DateOnly.FromDateTime(DateTime.UtcNow));
        bytes += LinuxTree.WriteFile(LinuxTree.Under(files, $"/share/metainfo/{facts.AppId}.metainfo.xml"), metainfo);
        if (facts.Registration.Notifications)
        {
            var service = FlatpakPackage.WriteDBusService(facts.AppId, facts.Executable);
            bytes += LinuxTree.WriteFile(LinuxTree.Under(files, $"/share/dbus-1/services/{facts.AppId}.service"), service);
        }
        if (image is not null)
        {
            foreach (var size in LinuxPackage.IconSizes.Where(size => size <= image.Width))
            {
                var icon = $"/share/icons/hicolor/{size}x{size}/apps/{facts.AppId}.png";
                bytes += LinuxTree.WriteFile(LinuxTree.Under(files, icon), PngWriter.Write(ImageScaler.Shrink(image, size, size)));
            }
        }

        LinuxTree.SetFolderModes(files);

        var manifest = new AbsolutePath(FlatpakPackage.ManifestFile(facts.AppId), staging);
        LinuxTree.WriteFile(manifest, FlatpakPackage.WriteManifest(facts));

        Manifest = manifest.Value;
        Architecture = facts.Architecture;
        Log.LogMessage(MessageImportance.Normal, "Spar: Flatpak layout of {0} {1} on {2}//{3} ({4}) in {5}: {6} KiB, {7}.",
            facts.AppId, facts.Version, FlatpakPackage.Runtime, facts.RuntimeVersion, facts.Architecture, staging.Value, bytes,
            image is null ? "no icon" : "the icon in hicolor");
        return true;
    }

    /// <summary>The Flatpak's facts, each checked; null after logging every problem found.</summary>
    private FlatpakFacts? Facts(bool hasIcon)
    {
        var problems = 0;

        var name = AppName.Trim();
        if (name.Length == 0)
        {
            Log.LogError("Spar.App", Code, null, null, 0, 0, 0, 0,
                "The Flatpak needs SparAppName, the name people see in the applications menu: set it in the app's project.");
            problems++;
        }

        var appId = AppId.Trim();
        if (!FlatpakPackage.IsFlatpakId(appId))
        {
            Invalid("SparAppId", AppId, "cannot name a Flatpak, whose ids have at least three parts, such as com.example.MyApp");
            problems++;
        }

        var version = Version.Trim();
        if (version.Length == 0)
        {
            Invalid("Version", Version, "cannot name the Flatpak's release: set the app's version, such as 1.4.0");
            problems++;
        }

        var architecture = LinuxPackage.Architectures(RuntimeIdentifier)?.Rpm;
        if (architecture is null)
        {
            Invalid("RuntimeIdentifier", RuntimeIdentifier, "is not one the Flatpak is built for: use linux-x64 or linux-arm64");
            problems++;
        }

        var categories = LinuxPackage.Categories(Categories);
        if (categories is null)
        {
            Invalid("SparAppCategories", Categories, LinuxPackage.CategoriesProblem);
            problems++;
        }

        var runtimeVersion = FlatpakPackage.RuntimeVersion(RuntimeVersion);
        if (runtimeVersion is null)
        {
            Invalid("SparFlatpakRuntimeVersion", RuntimeVersion, $"is not a branch of {FlatpakPackage.Runtime}: give one such as 51");
            problems++;
        }

        var permissions = FlatpakPackage.Permissions(Permissions, out var wrong);
        if (permissions is null)
        {
            Invalid("SparFlatpakPermissions", Permissions,
                $"holds '{wrong}', which is not one of Flatpak's permissions: give them separated by semicolons, each a long option without spaces, such as --share=network;--filesystem=xdg-documents");
            problems++;
        }

        var registration = RegistrationFacts.Load(TaskEnvironment, RegistrationFile, Log, Code);
        return problems > 0 || registration is null
            ? null
            : new FlatpakFacts(appId, name, Company.Trim(), Description.Trim(), version, License.Trim(), architecture!,
                Executable, hasIcon, categories!, runtimeVersion!, permissions!, registration);
    }

    private void Invalid(string property, string value, string why) =>
        Log.LogError("Spar.App", Code, null, null, 0, 0, 0, 0, "{0} '{1}' {2}.", property, value, why);
}
