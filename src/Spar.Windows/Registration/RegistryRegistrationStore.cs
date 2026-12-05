using System.Globalization;
using Microsoft.Win32;
using Spar.Registration;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;

namespace Spar.Windows.Registration;

/// <summary>
/// The bare executable's own registration on Windows (<c>docs/app-model.md</c> 3.25; the registration spike), under
/// the current user's <c>Software\Classes</c>, as the MSI writes it under <c>HKMU</c>: each link scheme and each file
/// type's ProgID start the executable with Spar's own argument, and, when the app asks, an entry in Settings' installed
/// apps whose uninstall command is <c>--spar-unregister</c>. A record under <c>Software\Spar\&lt;app id&gt;\Registration</c>
/// lists every key and value written, before they are written, so removal takes exactly those, also after a failed
/// write. Skipped with package identity (an MSIX) and where an MSI's <c>Software\Spar\&lt;app id&gt;</c> says
/// <c>Installer</c> = <c>msi</c>, per user or per machine.
/// </summary>
internal sealed class RegistryRegistrationStore : IRegistrationStore
{
    private const string Classes = @"Software\Classes";
    private const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string KeyEntry = "key:";
    private const string ValueEntry = "value:";
    private const string DefaultEntry = "default:";

    private readonly string _appId;
    private readonly RegistryKey _user;
    private readonly RegistryKey? _machine;
    private readonly bool _packaged;
    private readonly Action? _associationsChanged;

    /// <param name="appId">The app id the keys are named after.</param>
    /// <param name="user">The current user's root (<c>HKCU</c>, or a private hive in tests).</param>
    /// <param name="machine">The machine's root, read for a per-machine MSI's marker; null in tests.</param>
    /// <param name="unavailable">Why this run cannot register, or null.</param>
    /// <param name="packaged">Whether the process has package identity (an MSIX).</param>
    /// <param name="associationsChanged">Tells the shell that file types changed; null in tests.</param>
    public RegistryRegistrationStore(
        string appId,
        RegistryKey user,
        RegistryKey? machine,
        string? unavailable = null,
        bool packaged = false,
        Action? associationsChanged = null)
    {
        _appId = appId;
        _user = user;
        _machine = machine;
        Unavailable = unavailable;
        _packaged = packaged;
        _associationsChanged = associationsChanged;
    }

    public string? Unavailable { get; }

    public string? Installer => _packaged ? "MSIX package" : HasMsiMarker(_user) || (_machine is not null && HasMsiMarker(_machine)) ? "MSI" : null;

    private string SparKey => $@"Software\Spar\{_appId}";

    private string RecordKey => SparKey + @"\Registration";

    /// <summary>
    /// The store for this process: the current user's registry, unless <c>LOCALAPPDATA</c> was moved from the user's
    /// own folder (a black-box test's data root), which the registry cannot follow.
    /// </summary>
    public static RegistryRegistrationStore ForProcess(string appId)
    {
        var unavailable = MovedLocalAppData()
            ? "LOCALAPPDATA is not the user's own folder (a black-box test's data root), and the registry does not move with it"
            : null;
        return new RegistryRegistrationStore(appId, Registry.CurrentUser, Registry.LocalMachine, unavailable, HasPackageIdentity(), NotifyShell);
    }

    public string? ReadFingerprint()
    {
        using var record = _user.OpenSubKey(RecordKey);
        return record?.GetValue("Fingerprint") as string;
    }

    public void Write(RegistrationPlan plan)
    {
        Remove();
        var executable = plan.Executable;
        var quoted = "\"" + executable + "\"";
        var setup = plan.Setup;
        var entries = Entries(plan);

        // The record first, so a write that fails half-way is still removed whole.
        using (var record = _user.CreateSubKey(RecordKey))
        {
            record.SetValue("Executable", executable);
            record.SetValue("Written", entries.ToArray(), RegistryValueKind.MultiString);
        }

        foreach (var scheme in setup.Schemes)
        {
            using var key = _user.CreateSubKey($@"{Classes}\{scheme}");
            key.SetValue("", "URL:" + setup.Name);
            key.SetValue("URL Protocol", "");
            SetDefault(key, "DefaultIcon", quoted + ",0");
            SetDefault(key, @"shell\open\command", $"{quoted} --spar-link \"%1\"");
        }

        foreach (var type in setup.FileTypes)
        {
            var progId = ProgId(type.Extension);
            SetValue(_user, $@"{Classes}\{type.Extension}\OpenWithProgids", progId, "");
            if (TakesDefault(type))
            {
                SetDefault(_user, $@"{Classes}\{type.Extension}", progId);
            }

            using var key = _user.CreateSubKey($@"{Classes}\{progId}");
            key.SetValue("", type.Description);
            key.SetValue("AppUserModelID", _appId);
            SetDefault(key, "DefaultIcon", quoted + ",0");
            using (var open = key.CreateSubKey(@"shell\open"))
            {
                open.SetValue("MultiSelectModel", "Document");
            }

            SetDefault(key, @"shell\open\command", $"{quoted} --spar-file \"%1\"");
        }

        if (plan.InstalledAppsEntry)
        {
            WriteInstalledAppsEntry(plan, quoted);
        }

        using (var record = _user.CreateSubKey(RecordKey))
        {
            record.SetValue("Fingerprint", plan.Fingerprint);
        }

        if (setup.FileTypes.Count > 0)
        {
            _associationsChanged?.Invoke();
        }
    }

    public bool Remove()
    {
        string[] entries;
        using (var record = _user.OpenSubKey(RecordKey))
        {
            if (record is null)
            {
                return false;
            }

            entries = record.GetValue("Written") as string[] ?? [];
        }

        foreach (var entry in entries)
        {
            RemoveEntry(entry);
        }

        _user.DeleteSubKeyTree(RecordKey, throwOnMissingSubKey: false);
        DeleteIfEmpty(SparKey, stopAt: "Software");
        // Every file type wrote its OpenWithProgids value.
        if (entries.Any(entry => entry.StartsWith(ValueEntry, StringComparison.Ordinal)))
        {
            _associationsChanged?.Invoke();
        }

        return true;
    }

    /// <summary>A file type's ProgID: the app id and the extension without its dot, as the MSI names it.</summary>
    private string ProgId(string extension) => _appId + "." + extension[1..];

    /// <summary>
    /// Whether the app takes the type's default program: when it asks, and no other program holds it in the user's
    /// classes, so a program the user or another installer chose since is never taken back by a rewrite.
    /// </summary>
    private bool TakesDefault(FileTypeDeclaration type)
    {
        if (!type.IsDefault)
        {
            return false;
        }

        using var key = _user.OpenSubKey($@"{Classes}\{type.Extension}");
        return key?.GetValue("") is not string { Length: > 0 } current || current == ProgId(type.Extension);
    }

    /// <summary>Every key and value <see cref="Write"/> writes, as the record lists them.</summary>
    private List<string> Entries(RegistrationPlan plan)
    {
        var entries = new List<string>();
        foreach (var scheme in plan.Setup.Schemes)
        {
            entries.Add(KeyEntry + $@"{Classes}\{scheme}");
        }

        foreach (var type in plan.Setup.FileTypes)
        {
            var progId = ProgId(type.Extension);
            entries.Add(ValueEntry + $@"{Classes}\{type.Extension}\OpenWithProgids|{progId}");
            if (TakesDefault(type))
            {
                entries.Add(DefaultEntry + $@"{Classes}\{type.Extension}|{progId}");
            }

            entries.Add(KeyEntry + $@"{Classes}\{progId}");
        }

        if (plan.InstalledAppsEntry)
        {
            entries.Add(KeyEntry + $@"{Uninstall}\{_appId}");
        }

        return entries;
    }

    /// <summary>Settings' installed apps entry, with the spike's values; its uninstall command removes the registration.</summary>
    private void WriteInstalledAppsEntry(RegistrationPlan plan, string quoted)
    {
        using var key = _user.CreateSubKey($@"{Uninstall}\{_appId}");
        key.SetValue("DisplayName", plan.Setup.Name);
        if (plan.Setup.Version.Length > 0)
        {
            key.SetValue("DisplayVersion", plan.Setup.Version);
        }

        if (plan.Setup.Company is { } company)
        {
            key.SetValue("Publisher", company);
        }

        key.SetValue("DisplayIcon", plan.Executable + ",0");
        key.SetValue("InstallLocation", Path.GetDirectoryName(plan.Executable) ?? "");
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
        if (File.Exists(plan.Executable))
        {
            key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, (new FileInfo(plan.Executable).Length + 1023) / 1024), RegistryValueKind.DWord);
        }

        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("UninstallString", $"{quoted} {Unregistration.Argument}");
        key.SetValue("QuietUninstallString", $"{quoted} {Unregistration.Argument}");
    }

    /// <summary>Removes one recorded entry.</summary>
    private void RemoveEntry(string entry)
    {
        if (entry.StartsWith(KeyEntry, StringComparison.Ordinal))
        {
            var path = entry[KeyEntry.Length..];
            _user.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
            return;
        }

        var isValue = entry.StartsWith(ValueEntry, StringComparison.Ordinal);
        var isDefault = entry.StartsWith(DefaultEntry, StringComparison.Ordinal);
        if (!isValue && !isDefault)
        {
            return;
        }

        var rest = entry[(isValue ? ValueEntry.Length : DefaultEntry.Length)..];
        var bar = rest.LastIndexOf('|');
        if (bar < 0)
        {
            return;
        }

        var keyPath = rest[..bar];
        var name = rest[(bar + 1)..];
        using (var key = _user.OpenSubKey(keyPath, writable: true))
        {
            if (key is null)
            {
                return;
            }

            if (isValue)
            {
                key.DeleteValue(name, throwOnMissingValue: false);
            }
            else if (key.GetValue("") as string == name)
            {
                // Another program's default since then stays.
                key.DeleteValue("", throwOnMissingValue: false);
            }
        }

        DeleteIfEmpty(keyPath, stopAt: Classes);
    }

    /// <summary>Deletes the key at <paramref name="path"/> and its parents while they hold nothing, up to <paramref name="stopAt"/>.</summary>
    private void DeleteIfEmpty(string path, string stopAt)
    {
        while (path.Length > stopAt.Length && path.StartsWith(stopAt, StringComparison.OrdinalIgnoreCase))
        {
            using (var key = _user.OpenSubKey(path))
            {
                if (key is null)
                {
                    path = Parent(path);
                    continue;
                }

                if (key.ValueCount > 0 || key.SubKeyCount > 0)
                {
                    return;
                }
            }

            _user.DeleteSubKey(path, throwOnMissingSubKey: false);
            path = Parent(path);
        }
    }

    private static string Parent(string path) => path[..Math.Max(0, path.LastIndexOf('\\'))];

    private static void SetDefault(RegistryKey parent, string subKey, string value) => SetValue(parent, subKey, "", value);

    private static void SetValue(RegistryKey parent, string subKey, string name, string value)
    {
        using var key = parent.CreateSubKey(subKey);
        key.SetValue(name, value);
    }

    private bool HasMsiMarker(RegistryKey root)
    {
        using var key = root.OpenSubKey(SparKey);
        return string.Equals(key?.GetValue("Installer") as string, "msi", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether <c>LOCALAPPDATA</c> names another folder than the user's known one.</summary>
    internal static bool MovedLocalAppData()
    {
        var variable = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrEmpty(variable))
        {
            return false;
        }

        var known = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
        return !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(variable)), Path.TrimEndingDirectorySeparator(known), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether the process runs with package identity: <c>GetCurrentPackageFullName</c> answers anything but "no package".</summary>
    internal static bool HasPackageIdentity()
    {
        uint length = 0;
        var result = PInvoke.GetCurrentPackageFullName(ref length, Span<char>.Empty);
        return result != WIN32_ERROR.APPMODEL_ERROR_NO_PACKAGE;
    }

    /// <summary>
    /// The AppUserModelID Windows gave a packaged process (<c>PackageFamilyName!App</c>), or null without package
    /// identity. A packaged app's toasts show only under it: under the plain app id they are accepted and never shown.
    /// </summary>
    internal static string? PackagedAppUserModelId()
    {
        uint length = 0;
        if (PInvoke.GetCurrentApplicationUserModelId(ref length, Span<char>.Empty) != WIN32_ERROR.ERROR_INSUFFICIENT_BUFFER || length == 0)
        {
            return null;
        }

        var buffer = new char[length];
        if (PInvoke.GetCurrentApplicationUserModelId(ref length, buffer) != WIN32_ERROR.ERROR_SUCCESS || length == 0)
        {
            return null;
        }

        // The length counts the terminating null.
        return new string(buffer, 0, (int)length - 1);
    }

    /// <summary>Tells the shell that file associations changed, so Explorer shows the new ones without a sign-out.</summary>
    private static unsafe void NotifyShell() =>
        PInvoke.SHChangeNotify(SHCNE_ID.SHCNE_ASSOCCHANGED, SHCNF_FLAGS.SHCNF_IDLIST, null, null);
}
