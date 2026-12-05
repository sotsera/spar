using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Build.Framework;
using Spar.Sdk.Tasks.Icons;

namespace Spar.Sdk.Tasks.Packages;

/// <summary>The facts a deb and an rpm name, from the app's project.</summary>
internal sealed record LinuxFacts(
    string AppId,
    string PackageName,
    string Name,
    string Maintainer,
    string Description,
    string Version,
    string License,
    string DebArchitecture,
    string RpmArchitecture,
    string Executable,
    bool HasIcon,
    IReadOnlyList<string> Categories,
    RegistrationFacts Registration);

/// <summary>
/// The files Spar writes for the app's deb and rpm (decisions "M4a's decide-first questions", item 3, and "The
/// distribution spike's other proposals", item 2): the publication under <c>/usr/lib/&lt;app id&gt;/</c>, a desktop file
/// named after the app id (the id the host gives GTK, so the window and the dock find it), the icon in the hicolor
/// theme, and the packages' own metadata, Debian's <c>control</c> and rpm's spec. The executable links only glibc and
/// loads GTK 4 and WebKitGTK 6.0 at run time, so both packages name them by hand, at the host's minimums, with
/// <c>desktop-file-utils</c> and <c>shared-mime-info</c>, which index the desktop file's types for GIO.
/// </summary>
internal static partial class LinuxPackage
{
    /// <summary>The Linux host's minimums (<c>Spar.Linux.Prerequisites</c>; a test keeps them equal).</summary>
    public const string MinimumGtk = "4.10.0";

    public const string MinimumWebKit = "2.48.0";

    /// <summary>The spec's file name in the staging folder.</summary>
    public const string SpecFile = "package.spec";

    /// <summary>What <see cref="Categories"/> asks for, after the value in a SPAR147 or SPAR148 message.</summary>
    public const string CategoriesProblem =
        "is not a list of menu categories: give one or more freedesktop.org categories separated by semicolons, at least one of them a main category (AudioVideo, Development, Education, Game, Graphics, Network, Office, Science, Settings, System or Utility), such as Office;Finance";

    /// <summary>The hicolor sizes the icon is written in, each one the source is at least as large as.</summary>
    public static readonly int[] IconSizes = [16, 24, 32, 48, 64, 128, 256, 512];

    /// <summary>The Desktop Menu Specification's main categories.</summary>
    private static readonly string[] MainCategories =
        ["AudioVideo", "Audio", "Video", "Development", "Education", "Game", "Graphics", "Network", "Office", "Science", "Settings", "System", "Utility"];

    /// <summary>The folder the publication is installed in.</summary>
    public static string InstallFolder(string appId) => "/usr/lib/" + appId;

    /// <summary>The desktop file's path in the installed tree.</summary>
    public static string DesktopFile(string appId) => $"/usr/share/applications/{appId}.desktop";

    /// <summary>The icon's path in the installed tree, at one size.</summary>
    public static string IconFile(string appId, int size) => $"/usr/share/icons/hicolor/{size}x{size}/apps/{appId}.png";

    /// <summary>
    /// The package's name: the app id in lower case with hyphens for underscores, as Debian's names allow (lower-case
    /// letters, digits, <c>+ - .</c>, starting with a letter or digit); rpm takes the same name. An app id has no
    /// hyphen, so two ids differing in more than case never meet. Null when the id starts with an underscore.
    /// </summary>
    public static string? PackageName(string appId)
    {
        var name = appId.Trim().ToLowerInvariant().Replace('_', '-');
        return DebianName().IsMatch(name) ? name : null;
    }

    /// <summary>
    /// The version both packages carry: the project's <c>Version</c> with <c>~</c> for the prerelease's hyphen, so
    /// <c>1.2.0-preview.1</c> becomes <c>1.2.0~preview.1</c>, which dpkg and rpm both sort before <c>1.2.0</c>. Null when
    /// it does not start with a digit or holds a character neither takes.
    /// </summary>
    public static string? PackageVersion(string version)
    {
        var mapped = version.Trim().Replace('-', '~');
        return PackageVersionPattern().IsMatch(mapped) ? mapped : null;
    }

    /// <summary>Debian's and rpm's names for the runtime identifier's architecture, or null for another one.</summary>
    public static (string Deb, string Rpm)? Architectures(string runtimeIdentifier) => runtimeIdentifier switch
    {
        "linux-x64" => ("amd64", "x86_64"),
        "linux-arm64" => ("arm64", "aarch64"),
        _ => null,
    };

    /// <summary>
    /// The desktop file: the app's name and description, <paramref name="exec"/> (an <see cref="ExecArgument"/>: the
    /// executable by full path in the deb and the rpm, which add no command to <c>/usr/bin</c>, and the Flatpak's command,
    /// which Flatpak rewrites on export), its icon by name, the app id as the window class GTK reports, its menu
    /// categories, and the link schemes and file types it opens (<see cref="LinuxRegistration"/>).
    /// </summary>
    public static byte[] WriteDesktopFile(string appId, string name, string description, string exec, bool hasIcon, IReadOnlyList<string> categories, IReadOnlyList<string> mimeTypes)
    {
        var text = new StringBuilder();
        text.Append("[Desktop Entry]\n");
        text.Append("Type=Application\n");
        text.Append("Name=").Append(DesktopText(name)).Append('\n');
        if (description.Length > 0)
        {
            text.Append("Comment=").Append(DesktopText(description)).Append('\n');
        }

        var opens = mimeTypes.Count > 0 ? LinuxRegistration.OpenArguments : "";
        text.Append("Exec=").Append(DesktopText(exec + opens)).Append('\n');
        if (hasIcon)
        {
            text.Append("Icon=").Append(appId).Append('\n');
        }

        text.Append("Terminal=false\n");
        text.Append("StartupWMClass=").Append(appId).Append('\n');
        text.Append("Categories=").Append(string.Join(';', categories)).Append(";\n");
        if (mimeTypes.Count > 0)
        {
            text.Append("MimeType=").Append(string.Join(';', mimeTypes)).Append(";\n");
        }

        return Encoding.UTF8.GetBytes(text.ToString());
    }

    /// <summary>
    /// <c>SparAppCategories</c> as the desktop file's list: semicolon-separated names of ASCII letters, digits and
    /// hyphens, at least one of them a main category of the Desktop Menu Specification, which menus file the app under
    /// (AppStream's check in a Flatpak build refuses a desktop file without one). Null when the value is not such a list.
    /// </summary>
    public static IReadOnlyList<string>? Categories(string value)
    {
        var names = value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal).ToList();
        if (names.Count == 0 || !names.All(CategoryName().IsMatch))
        {
            return null;
        }

        return names.Any(MainCategories.Contains) ? names : null;
    }

    /// <summary>
    /// The app's icon from <c>SparAppIcon</c>, which the executable's build already checked; null without one, and null
    /// with <paramref name="failed"/> after <paramref name="invalid"/> reported a file that cannot be read.
    /// </summary>
    public static RgbaImage? ReadIcon(string icon, TaskEnvironment environment, Action<string, string, string> invalid, out bool failed)
    {
        failed = false;
        if (icon.Trim().Length == 0)
        {
            return null;
        }

        try
        {
            return PngReader.Read(File.ReadAllBytes(environment.GetAbsolutePath(icon)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PngFormatException)
        {
            invalid("SparAppIcon", icon, $"cannot be read: {exception.Message}");
            failed = true;
            return null;
        }
    }

    /// <summary>
    /// Debian's <c>DEBIAN/control</c>: the package, its version and architecture, the publisher as its maintainer, the
    /// installed size in KiB, the dependencies, and the description, its first line the synopsis.
    /// </summary>
    public static byte[] WriteControl(LinuxFacts facts, long installedKiB)
    {
        var (synopsis, rest) = Synopsis(facts);
        var text = new StringBuilder();
        text.Append("Package: ").Append(facts.PackageName).Append('\n');
        text.Append("Version: ").Append(facts.Version).Append('\n');
        text.Append("Architecture: ").Append(facts.DebArchitecture).Append('\n');
        text.Append("Maintainer: ").Append(OneLine(facts.Maintainer)).Append('\n');
        text.Append("Installed-Size: ").Append(installedKiB.ToString(CultureInfo.InvariantCulture)).Append('\n');
        text.Append("Depends: libgtk-4-1 (>= ").Append(Short(MinimumGtk)).Append("), libwebkitgtk-6.0-4 (>= ")
            .Append(Short(MinimumWebKit)).Append("), desktop-file-utils, shared-mime-info\n");
        text.Append("Section: misc\n");
        text.Append("Priority: optional\n");
        text.Append("Description: ").Append(synopsis).Append('\n');
        foreach (var line in rest)
        {
            // An extended description's lines start with a space; an empty one is " .".
            text.Append(' ').Append(line.Length == 0 ? "." : line).Append('\n');
        }

        return Encoding.UTF8.GetBytes(text.ToString());
    }

    /// <summary>
    /// rpm's spec: no debug package, no build-id links and none of the distribution's post-install steps (the NativeAOT
    /// executable is already stripped, and Fedora's build-id links under <c>/usr/lib/.build-id</c> would clash between
    /// two apps built from one runtime); the staged tree copied as it is, owned by root.
    /// </summary>
    public static byte[] WriteSpec(LinuxFacts facts, string stagedTree, IReadOnlyList<string> installedPaths)
    {
        var (synopsis, rest) = Synopsis(facts);
        var text = new StringBuilder();
        text.Append("# Written by Spar for ").Append(facts.AppId).Append(" (Spar.Sdk, Packages.targets); rebuilt on every publish.\n");
        text.Append("%global debug_package %{nil}\n");
        text.Append("%global __os_install_post %{nil}\n");
        text.Append("%global _build_id_links none\n");
        text.Append('\n');
        text.Append("Name: ").Append(facts.PackageName).Append('\n');
        text.Append("Version: ").Append(facts.Version).Append('\n');
        text.Append("Release: 1\n");
        text.Append("Summary: ").Append(SpecText(synopsis)).Append('\n');
        text.Append("License: ").Append(SpecText(OneLine(facts.License))).Append('\n');
        text.Append("Vendor: ").Append(SpecText(OneLine(facts.Maintainer))).Append('\n');
        text.Append("BuildArch: ").Append(facts.RpmArchitecture).Append('\n');
        text.Append("Requires: gtk4 >= ").Append(Short(MinimumGtk)).Append('\n');
        text.Append("Requires: webkitgtk6.0 >= ").Append(Short(MinimumWebKit)).Append('\n');
        text.Append("Requires: desktop-file-utils\n");
        text.Append("Requires: shared-mime-info\n");
        text.Append('\n');
        text.Append("%description\n");
        text.Append(SpecText(synopsis)).Append('\n');
        foreach (var line in rest)
        {
            text.Append(SpecText(line)).Append('\n');
        }

        text.Append('\n');
        text.Append("%install\n");
        // The build root is under the staging folder, whose path may hold a space: quoted, as the staged tree is.
        text.Append("mkdir -p \"%{buildroot}\"\n");
        text.Append("cp -a ").Append(SpecText(ShellQuote(stagedTree.TrimEnd('/') + "/usr"))).Append(" \"%{buildroot}/\"\n");
        text.Append('\n');
        text.Append("%files\n");
        text.Append("%defattr(-,root,root,-)\n");
        foreach (var path in installedPaths)
        {
            text.Append('"').Append(SpecText(path)).Append("\"\n");
        }

        return Encoding.UTF8.GetBytes(text.ToString());
    }

    /// <summary>The description's first line as the synopsis and the lines after it; the app's name when there is none.</summary>
    private static (string Synopsis, IReadOnlyList<string> Lines) Synopsis(LinuxFacts facts)
    {
        var lines = facts.Description.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(line => line.TrimEnd()).ToList();
        if (lines.Count == 0 || lines[0].Trim().Length == 0)
        {
            return (OneLine(facts.Name), []);
        }

        return (lines[0].Trim(), lines.Skip(1).ToList());
    }

    /// <summary><c>4.10.0</c> as <c>4.10</c>: the packages' own versions carry more parts, which compare greater.</summary>
    private static string Short(string version) =>
        version.EndsWith(".0", StringComparison.Ordinal) ? version[..^2] : version;

    private static string OneLine(string value) =>
        string.Join(' ', value.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();

    /// <summary>A desktop file's string value: backslash, newline, tab and carriage return escaped.</summary>
    private static string DesktopText(string value) =>
        value.Replace("\\", "\\\\").Replace("\n", "\\n").Replace("\t", "\\t").Replace("\r", "\\r");

    /// <summary>
    /// One argument of a desktop file's <c>Exec</c>: quoted in double quotes when it has a reserved character, with
    /// <c>" ` $ \</c> escaped inside them, and <c>%</c> doubled (the Desktop Entry Specification, "The Exec key").
    /// </summary>
    internal static string ExecArgument(string argument)
    {
        var doubled = argument.Replace("%", "%%");
        if (!doubled.Any(c => " \t\n\"'\\><~|&;$*?#()`".Contains(c)))
        {
            return doubled;
        }

        var escaped = new StringBuilder("\"");
        foreach (var c in doubled)
        {
            if (c is '"' or '`' or '$' or '\\')
            {
                escaped.Append('\\');
            }

            escaped.Append(c);
        }

        return escaped.Append('"').ToString();
    }

    /// <summary>A spec's text: <c>%</c> doubled, so rpm expands no macro the project's values hold.</summary>
    private static string SpecText(string value) => value.Replace("%", "%%");

    /// <summary>A path for <c>/bin/sh</c>, in single quotes.</summary>
    internal static string ShellQuote(string value) => "'" + value.Replace("'", "'\\''") + "'";

    [GeneratedRegex("^[a-z0-9][a-z0-9+.-]+$")]
    private static partial Regex DebianName();

    [GeneratedRegex("^[A-Za-z0-9-]+$")]
    private static partial Regex CategoryName();

    // Debian takes letters, digits and . + ~ in a version without a revision; rpm takes the same.
    [GeneratedRegex("^[0-9][A-Za-z0-9.+~]*$")]
    private static partial Regex PackageVersionPattern();
}
