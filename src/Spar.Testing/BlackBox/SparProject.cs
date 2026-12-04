namespace Spar.Testing;

/// <summary>
/// A tested app as the black-box fixture launches it: what the generated <c>Projects</c> class gives for each
/// <c>SparTestedApplication</c> of a test project with <c>&lt;SparBlackBoxTests&gt;true&lt;/SparBlackBoxTests&gt;</c>,
/// as in <c>SparBlackBox.LaunchAsync(Projects.Notebook)</c>. The build publishes the app's Production NativeAOT
/// executable into the test project's <c>obj/</c> and copies it beside the tests, so the path works from the test
/// project's build output and from a publish folder of it alike.
/// </summary>
public sealed class SparProject
{
    /// <summary>The folder beside the tests that holds each tested app's executable, one folder per app.</summary>
    internal const string AppsFolder = "spar-apps";

    private readonly string _executable;
    private readonly string? _builtPath;

    /// <summary>The app's name: its assembly's, which also names its executable and the <c>Projects</c> property.</summary>
    public string Name { get; }

    /// <summary>The app id (<c>SparAppId</c>), which names its per-user folder.</summary>
    public string AppId { get; }

    /// <summary>
    /// The executable the black-box fixture launches: the one <see cref="InstalledVariable"/> names when it is set, so the
    /// same tests run against an installed copy of the app (from its MSI, MSIX, deb or rpm); otherwise the app's Production
    /// executable beside the tests, <c>spar-apps/&lt;name&gt;/&lt;executable&gt;</c>.
    /// </summary>
    public string ExecutablePath => _builtPath ?? Installed ?? Path.Combine(AppContext.BaseDirectory, AppsFolder, Name, _executable);

    /// <summary>
    /// The variable that points this app's black-box tests at an installed copy: <c>SPAR_BLACKBOX_EXECUTABLE_</c> and the
    /// app's name in upper case, other characters than letters and digits as <c>_</c> (<c>SPAR_BLACKBOX_EXECUTABLE_NOTEBOOK</c>),
    /// set to the installed executable's full path.
    /// </summary>
    public string InstalledVariable
    {
        get
        {
            var name = Name.Select(c => char.IsAsciiLetterOrDigit(c) ? char.ToUpperInvariant(c) : '_');
            return "SPAR_BLACKBOX_EXECUTABLE_" + string.Concat(name);
        }
    }

    /// <summary>The installed executable <see cref="InstalledVariable"/> names, as a full path; null when it is not set.</summary>
    public string? Installed
    {
        get
        {
            var path = Environment.GetEnvironmentVariable(InstalledVariable);
            return string.IsNullOrEmpty(path) ? null : Path.GetFullPath(path);
        }
    }

    /// <summary>The app's project folder on the machine that built the tests.</summary>
    public string ProjectDirectory { get; }

    public SparProject(string name, string appId, string executable, string projectDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentException.ThrowIfNullOrEmpty(appId);
        ArgumentException.ThrowIfNullOrEmpty(executable);
        Name = name;
        AppId = appId;
        _executable = executable;
        ProjectDirectory = projectDirectory;
    }

    /// <summary>
    /// An executable a runner built elsewhere, by its absolute path, for Spar's own tests: a Development build of a test
    /// app, or a build with another page-security declaration (read by the build, so an executable of its own). Its app id
    /// is the folder name the build uses (a Development build's ends in <c>.Development</c>).
    /// </summary>
    internal static SparProject Built(string executablePath, string name, string appId) =>
        new(name, appId, Path.GetFileName(executablePath), Path.GetDirectoryName(executablePath) ?? "", executablePath);

    private SparProject(string name, string appId, string executable, string projectDirectory, string builtPath)
        : this(name, appId, executable, projectDirectory)
    {
        _builtPath = Path.GetFullPath(builtPath);
    }

    public override string ToString() => $"{Name} ({AppId})";
}
