using System.Security;
using System.Text;
using Spar.Registration;

namespace Spar.Linux.Registration;

/// <summary>
/// The bare executable's own registration on Linux (<c>docs/app-model.md</c> 3.25), for an app shipped as a plain
/// archive: the user's own desktop file, <c>applications/&lt;app id&gt;.desktop</c> under <c>XDG_DATA_HOME</c>, as the
/// deb's, with the executable's path and the declared link schemes and file types in <c>MimeType</c>, and the MIME types
/// Spar defines in <c>mime/packages/&lt;app id&gt;.xml</c>; then <c>update-desktop-database</c> and
/// <c>update-mime-database</c> on those folders when they are installed. Its <c>X-Spar-Registration</c> key, the
/// fingerprint, marks the file as Spar's: a desktop file without it is the user's, never read, rewritten or removed.
/// Skipped inside a Flatpak, and where a system package installed the app's desktop file under <c>XDG_DATA_DIRS</c>.
/// </summary>
internal sealed class XdgRegistrationStore : IRegistrationStore
{
    private const string FingerprintKey = "X-Spar-Registration=";
    private const string MimeInfo = "http://www.freedesktop.org/standards/shared-mime-info";

    /// <summary>How long each database tool may run.</summary>
    private const int ToolMilliseconds = 10_000;

    private readonly string _appId;
    private readonly string _dataHome;
    private readonly IReadOnlyList<string> _systemData;
    private readonly bool _inFlatpak;
    private readonly Func<string, IReadOnlyList<string>, bool> _runTool;

    /// <param name="appId">The app id the files are named after.</param>
    /// <param name="dataHome">The user's data folder (<c>XDG_DATA_HOME</c>).</param>
    /// <param name="systemData">The system's data folders (<c>XDG_DATA_DIRS</c>), where a package installs its desktop file.</param>
    /// <param name="inFlatpak">Whether the app runs inside a Flatpak, which exports its own.</param>
    /// <param name="runTool">Runs a database tool with its arguments; false when it is not installed or failed.</param>
    public XdgRegistrationStore(
        string appId,
        string dataHome,
        IReadOnlyList<string> systemData,
        bool inFlatpak,
        Func<string, IReadOnlyList<string>, bool> runTool)
    {
        _appId = appId;
        _dataHome = dataHome;
        _systemData = systemData;
        _inFlatpak = inFlatpak;
        _runTool = runTool;
    }

    public string? Unavailable => null;

    public string? Installer => _inFlatpak
        ? "Flatpak"
        : _systemData.Any(folder => File.Exists(Path.Combine(folder, "applications", _appId + ".desktop"))) ? "system package" : null;

    /// <summary>The user's desktop file.</summary>
    public string DesktopFile => Path.Combine(_dataHome, "applications", _appId + ".desktop");

    /// <summary>The shared-mime-info file for the types Spar defines.</summary>
    public string MimeFile => Path.Combine(_dataHome, "mime", "packages", _appId + ".xml");

    /// <summary>The store for this process: the XDG folders of its environment.</summary>
    public static XdgRegistrationStore ForProcess(string appId)
    {
        var folders = SystemServices.LauncherEntry.DataFolders();
        return new XdgRegistrationStore(appId, folders[0], folders[1..], Prerequisites.InFlatpak(File.Exists), RunTool);
    }

    public string? ReadFingerprint()
    {
        if (!File.Exists(DesktopFile))
        {
            return null;
        }

        foreach (var line in File.ReadLines(DesktopFile))
        {
            if (line.StartsWith(FingerprintKey, StringComparison.Ordinal))
            {
                return line[FingerprintKey.Length..].Trim();
            }
        }

        return null;
    }

    public void Write(RegistrationPlan plan)
    {
        if (File.Exists(DesktopFile) && ReadFingerprint() is null)
        {
            throw new IOException($"{DesktopFile} exists and is not Spar's: the user's own desktop file is left as it is.");
        }

        Remove();
        var mimeTypes = MimeTypes(plan.Setup);
        WriteFile(DesktopFile, DesktopEntry(plan, mimeTypes));
        var mimeInfo = MimeInfoFile(plan.Setup);
        if (mimeInfo is not null)
        {
            WriteFile(MimeFile, mimeInfo);
        }

        UpdateDatabases(mimeInfo is not null);
    }

    public bool Remove()
    {
        if (ReadFingerprint() is null)
        {
            return false;
        }

        File.Delete(DesktopFile);
        var hadMime = File.Exists(MimeFile);
        if (hadMime)
        {
            File.Delete(MimeFile);
        }

        UpdateDatabases(hadMime);
        return true;
    }

    /// <summary>The desktop file's <c>MimeType</c> entries: a scheme handler per scheme, then each file type's MIME type.</summary>
    private List<string> MimeTypes(RegistrationSetup setup) =>
    [
        .. setup.Schemes.Select(scheme => "x-scheme-handler/" + scheme),
        .. setup.FileTypes.Select(type => type.MimeType ?? RegistrationRules.DefaultMimeType(_appId, type.Extension)),
    ];

    /// <summary>The desktop file, as the packages write it, with the executable's own path and the fingerprint.</summary>
    private string DesktopEntry(RegistrationPlan plan, List<string> mimeTypes)
    {
        var exec = ExecArgument(plan.Executable) + (mimeTypes.Count > 0 ? " --spar-open %U" : "");
        var text = new StringBuilder();
        text.Append("[Desktop Entry]\n");
        text.Append("Type=Application\n");
        text.Append("Name=").Append(DesktopText(plan.Setup.Name)).Append('\n');
        text.Append("Exec=").Append(DesktopText(exec)).Append('\n');
        text.Append("Terminal=false\n");
        text.Append("StartupWMClass=").Append(_appId).Append('\n');
        if (mimeTypes.Count > 0)
        {
            text.Append("MimeType=").Append(string.Join(';', mimeTypes)).Append(";\n");
        }

        text.Append(FingerprintKey).Append(plan.Fingerprint).Append('\n');
        return text.ToString();
    }

    /// <summary>The shared-mime-info file for the types whose MIME type Spar defines, or null when there are none.</summary>
    private string? MimeInfoFile(RegistrationSetup setup)
    {
        var defined = setup.FileTypes.Where(type => type.MimeType is null).ToList();
        if (defined.Count == 0)
        {
            return null;
        }

        var text = new StringBuilder();
        text.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n");
        text.Append("<mime-info xmlns=\"").Append(MimeInfo).Append("\">\n");
        foreach (var type in defined)
        {
            text.Append("  <mime-type type=\"").Append(RegistrationRules.DefaultMimeType(_appId, type.Extension)).Append("\">\n");
            text.Append("    <comment>").Append(SecurityElement.Escape(type.Description)).Append("</comment>\n");
            text.Append("    <glob pattern=\"*").Append(type.Extension).Append("\" />\n");
            text.Append("  </mime-type>\n");
        }

        text.Append("</mime-info>\n");
        return text.ToString();
    }

    /// <summary>The desktop and MIME databases of the user's folders, when their tools are installed.</summary>
    private void UpdateDatabases(bool mime)
    {
        _runTool("update-desktop-database", [Path.Combine(_dataHome, "applications")]);
        if (mime)
        {
            _runTool("update-mime-database", [Path.Combine(_dataHome, "mime")]);
        }
    }

    /// <summary>Writes through a temporary file, so a crash never leaves half a desktop file.</summary>
    private static void WriteFile(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temporary, path, overwrite: true);
    }

    private static bool RunTool(string tool, IReadOnlyList<string> arguments) =>
        ChildProcess.Run(tool, arguments, captureOutput: false, ToolMilliseconds) is { Started: true, ExitCode: 0 };

    /// <summary>A desktop file's string value: backslash, newline, tab and carriage return escaped.</summary>
    private static string DesktopText(string value) =>
        value.Replace("\\", "\\\\").Replace("\n", "\\n").Replace("\t", "\\t").Replace("\r", "\\r");

    /// <summary>
    /// One argument of <c>Exec</c>: in double quotes when it has a reserved character, with <c>" ` $ \</c> escaped inside
    /// them, and <c>%</c> doubled (the Desktop Entry Specification, "The Exec key").
    /// </summary>
    private static string ExecArgument(string argument)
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
}
