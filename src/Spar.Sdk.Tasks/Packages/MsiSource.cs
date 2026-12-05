using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace Spar.Sdk.Tasks.Packages;

/// <summary>The facts an MSI names, from the app's project; the files are the publication's, relative to it.</summary>
internal sealed record MsiFacts(
    string AppId,
    string Name,
    string Manufacturer,
    string Description,
    string Version,
    string Architecture,
    string Executable,
    string PublishDirectory,
    IReadOnlyList<string> Files,
    string Icon,
    RegistrationFacts Registration)
{
    /// <summary>The PNG the app's notifications show, in the staging folder; empty when it declares none or has no icon.</summary>
    public string NotificationIcon { get; init; } = "";
}

/// <summary>
/// The WiX source and project Spar writes for the app's MSI (decisions "M4a's decide-first questions", item 5, "The MSI
/// needs the app's own WiX" and "The MSI installs per user by default"): one dual-purpose package, per user by default
/// (<c>%LOCALAPPDATA%\Programs\&lt;name&gt;</c>, no administrator rights) and per machine with <c>ALLUSERS=1</c>; its
/// upgrade code a name-based GUID of the app id, so every version upgrades the last, and a major upgrade on every
/// version, the same version included; a Start menu shortcut carrying the app id as its AppUserModelID, as the host
/// sets it for the process; and the link schemes and file types the app declares, under <c>HKMU\Software\Classes</c>.
/// The project builds with the app's own <c>WixToolset.Sdk</c>, imported from its restored folder, so no restore and
/// none of the app's <c>Directory.Build.*</c> files take part.
/// </summary>
internal static class MsiSource
{
    /// <summary>The WiX source's file name in the staging folder.</summary>
    public const string SourceFile = "Package.wxs";

    /// <summary>The project's file name in the staging folder.</summary>
    public const string ProjectFile = "Msi.wixproj";

    /// <summary>The executable's file id, which the shortcut's component does not name (ICE69): it targets the folder's path.</summary>
    private const string ExecutableId = "AppExecutable";

    /// <summary>The notifications' icon, a PNG the package installs beside the executable.</summary>
    public const string NotificationIconFile = "notification-icon.png";

    private const string NotificationIconId = "NotificationIcon";

    private const string Wix = "http://wixtoolset.org/schemas/v4/wxs";

    /// <summary>The namespace of Spar's MSI upgrade codes, for the name-based GUID of an app (RFC 9562, version 5).</summary>
    private static readonly Guid UpgradeNamespace = new("8c3e1f6a-2b7d-4f59-a1e4-6d0c9b3a7e52");

    /// <summary>
    /// The product version Windows Installer compares: the first three numbers of the project's <c>FileVersion</c>
    /// (by default the version's numbers), the first two at most 255 and the third at most 65535; null when it is not
    /// one. A fourth number is dropped: Windows Installer ignores it when it compares versions.
    /// </summary>
    public static string? ProductVersion(string fileVersion)
    {
        var parts = fileVersion.Trim().Split('.');
        if (parts.Length is < 1 or > 4)
        {
            return null;
        }

        int[] limits = [byte.MaxValue, byte.MaxValue, ushort.MaxValue, ushort.MaxValue];
        var numbers = new int[3];
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0
                || !parts[i].All(char.IsAsciiDigit)
                || !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                || number > limits[i])
            {
                return null;
            }

            if (i < numbers.Length)
            {
                numbers[i] = number;
            }
        }

        return string.Join('.', numbers);
    }

    /// <summary>The app's upgrade code: a name-based GUID of its id, the same for every version and every build.</summary>
    public static Guid UpgradeCode(string appId)
    {
        var bytes = new byte[16 + Encoding.UTF8.GetByteCount(appId)];
        _ = UpgradeNamespace.TryWriteBytes(bytes, bigEndian: true, out _);
        Encoding.UTF8.GetBytes(appId, bytes.AsSpan(16));

        var hash = SHA1.HashData(bytes);
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash.AsSpan(0, 16), bigEndian: true);
    }

    /// <summary>
    /// Whether <paramref name="name"/> can name the install folder: a file name Windows accepts, with no trailing dot or
    /// space and no device name such as <c>CON</c>.
    /// </summary>
    public static bool IsFolderName(string name)
    {
        char[] invalid = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];
        if (name.Length == 0 || name.IndexOfAny(invalid) >= 0 || name.Any(char.IsControl) || name.EndsWith('.') || name.EndsWith(' '))
        {
            return false;
        }

        string[] devices = ["CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"];
        var stem = name.Split('.')[0].TrimEnd();
        return !devices.Contains(stem, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The WiX source, UTF-8 with LF line ends.</summary>
    public static byte[] WriteSource(MsiFacts facts) => Xml(xml =>
    {
        xml.WriteStartElement("Wix", Wix);
        xml.WriteStartElement("Package", Wix);
        xml.WriteAttributeString("Name", Text(facts.Name));
        xml.WriteAttributeString("Manufacturer", Text(facts.Manufacturer));
        xml.WriteAttributeString("Version", facts.Version);
        xml.WriteAttributeString("UpgradeCode", UpgradeCode(facts.AppId).ToString("D").ToUpperInvariant());
        xml.WriteAttributeString("Scope", "perUserOrMachine");

        // Every version replaces the installed one, the same version too (a rebuild, or 1.4.0 after 1.4.0-beta, which
        // Windows Installer cannot tell apart); only an older one is refused.
        xml.WriteStartElement("MajorUpgrade", Wix);
        xml.WriteAttributeString("AllowSameVersionUpgrades", "yes");
        xml.WriteAttributeString("DowngradeErrorMessage", "A newer version of [ProductName] is already installed.");
        xml.WriteEndElement();

        xml.WriteStartElement("MediaTemplate", Wix);
        xml.WriteAttributeString("EmbedCab", "yes");
        xml.WriteEndElement();

        WriteProductInformation(xml, facts);
        WriteDirectories(xml, facts);

        xml.WriteStartElement("Feature", Wix);
        xml.WriteAttributeString("Id", "App");
        WriteFiles(xml, facts);
        WriteShortcut(xml, facts);
        WriteRegistration(xml, facts);
        xml.WriteEndElement();

        xml.WriteEndElement();
        xml.WriteEndElement();
    });

    /// <summary>
    /// The project that builds the source with WiX's own MSBuild logic: WiX's SDK imported from the app's restored
    /// <c>WixToolset.Sdk</c>, the package written to <c>bin\</c> beside it.
    /// </summary>
    public static byte[] WriteProject(string wixSdk, string outputName, string architecture) => Xml(xml =>
    {
        xml.WriteComment(" Written by Spar for the app's MSI (Packages.targets); built in-process, never by hand. ");
        xml.WriteStartElement("Project");

        // The app's own Directory.Build.* and central package versions are for its C# projects, not this one.
        xml.WriteStartElement("PropertyGroup");
        xml.WriteElementString("ImportDirectoryBuildProps", "false");
        xml.WriteElementString("ImportDirectoryBuildTargets", "false");
        xml.WriteElementString("ImportDirectoryPackagesProps", "false");
        xml.WriteEndElement();

        WriteImport(xml, Path.Combine(wixSdk, "Sdk", "Sdk.props"));

        xml.WriteStartElement("PropertyGroup");
        xml.WriteElementString("OutputType", "Package");
        xml.WriteElementString("OutputName", Escape(outputName));
        xml.WriteElementString("InstallerPlatform", architecture);
        xml.WriteElementString("OutputPath", "bin\\");
        xml.WriteElementString("EnableDefaultCompileItems", "false");

        // ICE57 cannot tell a dual-purpose package's per-user-or-machine key path from a per-machine one, and ICE61
        // reports the same-version upgrade the package asks for on purpose.
        xml.WriteElementString("SuppressIces", "ICE57;ICE61");
        xml.WriteEndElement();

        xml.WriteStartElement("ItemGroup");
        xml.WriteStartElement("Compile");
        xml.WriteAttributeString("Include", SourceFile);
        xml.WriteEndElement();
        xml.WriteEndElement();

        WriteImport(xml, Path.Combine(wixSdk, "Sdk", "Sdk.targets"));
        xml.WriteEndElement();
    });

    private static void WriteProductInformation(XmlWriter xml, MsiFacts facts)
    {
        if (facts.Description.Length > 0)
        {
            xml.WriteStartElement("SummaryInformation", Wix);
            xml.WriteAttributeString("Description", Text(facts.Description));
            xml.WriteEndElement();
            WriteProperty(xml, "ARPCOMMENTS", facts.Description);
        }

        if (facts.Icon.Length > 0)
        {
            xml.WriteStartElement("Icon", Wix);
            xml.WriteAttributeString("Id", "AppIcon.ico");
            xml.WriteAttributeString("SourceFile", Text(facts.Icon));
            xml.WriteEndElement();
            WriteProperty(xml, "ARPPRODUCTICON", "AppIcon.ico");
        }
    }

    /// <summary>
    /// The install folder, <c>ProgramFiles64Folder\&lt;name&gt;</c>, which Windows Installer moves to the user's
    /// <c>%LOCALAPPDATA%\Programs</c> for a per-user install, with the publication's subfolders under it.
    /// </summary>
    private static void WriteDirectories(XmlWriter xml, MsiFacts facts)
    {
        xml.WriteStartElement("StandardDirectory", Wix);
        xml.WriteAttributeString("Id", "ProgramFiles64Folder");
        xml.WriteStartElement("Directory", Wix);
        xml.WriteAttributeString("Id", "INSTALLFOLDER");
        xml.WriteAttributeString("Name", Text(facts.Name));
        WriteSubfolders(xml, Subfolders(facts.Files), "");
        xml.WriteEndElement();
        xml.WriteEndElement();

        xml.WriteStartElement("StandardDirectory", Wix);
        xml.WriteAttributeString("Id", "ProgramMenuFolder");
        xml.WriteEndElement();
    }

    private static void WriteSubfolders(XmlWriter xml, List<string> folders, string parent)
    {
        foreach (var folder in folders)
        {
            var name = Path.GetFileName(folder);
            if (Path.GetDirectoryName(folder) is not { } folderParent || folderParent != parent)
            {
                continue;
            }

            xml.WriteStartElement("Directory", Wix);
            xml.WriteAttributeString("Id", DirectoryId(folders, folder));
            xml.WriteAttributeString("Name", Text(name));
            WriteSubfolders(xml, folders, folder);
            xml.WriteEndElement();
        }
    }

    /// <summary>One component per file, its file the key path; WiX gives each a stable GUID from its folder and name.</summary>
    private static void WriteFiles(XmlWriter xml, MsiFacts facts)
    {
        var folders = Subfolders(facts.Files);
        foreach (var file in facts.Files)
        {
            var folder = Path.GetDirectoryName(file) ?? "";
            xml.WriteStartElement("Component", Wix);
            xml.WriteAttributeString("Directory", folder.Length == 0 ? "INSTALLFOLDER" : DirectoryId(folders, folder));

            xml.WriteStartElement("File", Wix);
            if (file == facts.Executable)
            {
                xml.WriteAttributeString("Id", ExecutableId);
            }

            xml.WriteAttributeString("Source", Text(Path.Combine(facts.PublishDirectory, file)));
            xml.WriteAttributeString("KeyPath", "yes");
            xml.WriteEndElement();

            xml.WriteEndElement();
        }
    }

    /// <summary>
    /// The Start menu shortcut, in a component of its own: a dual-purpose package's Start menu is the user's or every
    /// user's, so its key path is a value under <c>HKMU</c> (the user's or the machine's software key), not a file.
    /// </summary>
    private static void WriteShortcut(XmlWriter xml, MsiFacts facts)
    {
        xml.WriteStartElement("Component", Wix);
        xml.WriteAttributeString("Id", "StartMenuShortcut");
        xml.WriteAttributeString("Directory", "ProgramMenuFolder");

        xml.WriteStartElement("Shortcut", Wix);
        xml.WriteAttributeString("Id", "StartMenuShortcut");
        xml.WriteAttributeString("Name", Text(facts.Name));
        if (facts.Description.Length > 0)
        {
            xml.WriteAttributeString("Description", Text(facts.Description));
        }

        xml.WriteAttributeString("Target", $"[INSTALLFOLDER]{Text(facts.Executable)}");
        xml.WriteAttributeString("WorkingDirectory", "INSTALLFOLDER");
        xml.WriteStartElement("ShortcutProperty", Wix);
        xml.WriteAttributeString("Key", "System.AppUserModel.ID");
        xml.WriteAttributeString("Value", facts.AppId);
        xml.WriteEndElement();
        if (facts.Registration.Notifications)
        {
            xml.WriteStartElement("ShortcutProperty", Wix);
            xml.WriteAttributeString("Key", "System.AppUserModel.ToastActivatorCLSID");
            xml.WriteAttributeString("Value", ToastActivatorId.For(facts.AppId).ToString("B").ToUpperInvariant());
            xml.WriteEndElement();
        }

        xml.WriteEndElement();

        xml.WriteStartElement("RegistryValue", Wix);
        xml.WriteAttributeString("Root", "HKMU");
        xml.WriteAttributeString("Key", $"Software\\Spar\\{facts.AppId}");
        xml.WriteAttributeString("Name", "Installer");
        xml.WriteAttributeString("Type", "string");
        xml.WriteAttributeString("Value", "msi");
        xml.WriteAttributeString("KeyPath", "yes");
        xml.WriteEndElement();

        xml.WriteEndElement();
    }

    /// <summary>
    /// The link schemes and file types (<c>docs/app-model.md</c> 3.24), as the registration spike registered them, in a
    /// component of their own whose key path is a value under <c>HKMU</c>, as the shortcut's is. Each scheme and each
    /// type's ProgID (<c>&lt;app id&gt;.&lt;extension&gt;</c>) starts the executable with Spar's own argument and one link
    /// or path; a type is offered in "Open with", and is its extension's default program only when the app asks.
    /// Windows Installer removes every value when the package is removed.
    /// </summary>
    private static void WriteRegistration(XmlWriter xml, MsiFacts facts)
    {
        if (facts.Registration.IsEmpty)
        {
            return;
        }

        var executable = $"\"[#{ExecutableId}]\"";
        xml.WriteStartElement("Component", Wix);
        xml.WriteAttributeString("Id", "Registration");
        xml.WriteAttributeString("Directory", "INSTALLFOLDER");

        WriteValue(xml, $"Software\\Spar\\{facts.AppId}", "Registration", "1", keyPath: true);
        foreach (var scheme in facts.Registration.Schemes)
        {
            var key = $"Software\\Classes\\{scheme}";
            WriteValue(xml, key, null, $"URL:{Formatted(facts.Name)}");
            WriteValue(xml, key, "URL Protocol", "");
            WriteValue(xml, key + "\\DefaultIcon", null, executable + ",0");
            WriteValue(xml, key + "\\shell\\open\\command", null, $"{executable} --spar-link \"%1\"");
        }

        foreach (var type in facts.Registration.FileTypes)
        {
            var progId = ProgId(facts.AppId, type.Extension);
            var extensionKey = $"Software\\Classes\\{type.Extension}";
            WriteValue(xml, extensionKey + "\\OpenWithProgids", progId, "");
            if (type.IsDefault)
            {
                WriteValue(xml, extensionKey, null, progId);
            }

            var key = $"Software\\Classes\\{progId}";
            WriteValue(xml, key, null, Formatted(type.Description));
            WriteValue(xml, key, "AppUserModelID", facts.AppId);
            WriteValue(xml, key + "\\DefaultIcon", null, executable + ",0");
            WriteValue(xml, key + "\\shell\\open", "MultiSelectModel", "Document");
            WriteValue(xml, key + "\\shell\\open\\command", null, $"{executable} --spar-file \"%1\"");
        }

        if (facts.Registration.Notifications)
        {
            WriteToastActivator(xml, facts, executable);
        }

        xml.WriteEndElement();

        if (facts.NotificationIcon.Length > 0)
        {
            xml.WriteStartElement("Component", Wix);
            xml.WriteAttributeString("Directory", "INSTALLFOLDER");
            xml.WriteStartElement("File", Wix);
            xml.WriteAttributeString("Id", NotificationIconId);
            xml.WriteAttributeString("Name", NotificationIconFile);
            xml.WriteAttributeString("Source", Text(facts.NotificationIcon));
            xml.WriteAttributeString("KeyPath", "yes");
            xml.WriteEndElement();
            xml.WriteEndElement();
        }
    }

    /// <summary>
    /// The notifications' name, icon and activator (decision "The registration spike's proposals", items 1 and 2;
    /// <c>docs/app-model.md</c> 3.26), as the spike's MSI wrote them: the AppUserModelId key with its
    /// <c>CustomActivator</c>, and the activator's COM server, the executable with <c>-ToastActivated</c>, under the app
    /// id's CLSID (<see cref="ToastActivatorId"/>), as the MSIX's and the bare executable's are. The running app finds the
    /// installer's marker and writes none of these itself.
    /// </summary>
    private static void WriteToastActivator(XmlWriter xml, MsiFacts facts, string executable)
    {
        var clsid = ToastActivatorId.For(facts.AppId).ToString("B").ToUpperInvariant();
        var app = $"Software\\Classes\\AppUserModelId\\{facts.AppId}";
        WriteValue(xml, app, "DisplayName", Formatted(facts.Name));
        WriteValue(xml, app, "CustomActivator", clsid);
        if (facts.NotificationIcon.Length > 0)
        {
            WriteValue(xml, app, "IconUri", $"[#{NotificationIconId}]");
        }

        WriteValue(xml, $"Software\\Classes\\CLSID\\{clsid}\\LocalServer32", null, $"{executable} {ToastActivatorId.Argument}");
    }

    /// <summary>The ProgID of a declared file type: the app id and the extension without its dot.</summary>
    public static string ProgId(string appId, string extension) => appId + "." + extension[1..];

    /// <summary>A string value under <c>HKMU</c>; <paramref name="name"/> null for the key's default value.</summary>
    private static void WriteValue(XmlWriter xml, string key, string? name, string value, bool keyPath = false)
    {
        xml.WriteStartElement("RegistryValue", Wix);
        xml.WriteAttributeString("Root", "HKMU");
        xml.WriteAttributeString("Key", key);
        if (name is not null)
        {
            xml.WriteAttributeString("Name", name);
        }

        xml.WriteAttributeString("Type", "string");
        xml.WriteAttributeString("Value", Text(value));
        if (keyPath)
        {
            xml.WriteAttributeString("KeyPath", "yes");
        }

        xml.WriteEndElement();
    }

    /// <summary>Text a registry value holds as it is: Windows Installer would otherwise read <c>[…]</c> and <c>{…}</c> in it.</summary>
    private static string Formatted(string value)
    {
        var escaped = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (c is '[' or ']' or '{' or '}')
            {
                escaped.Append("[\\").Append(c).Append(']');
            }
            else
            {
                escaped.Append(c);
            }
        }

        return escaped.ToString();
    }

    private static void WriteProperty(XmlWriter xml, string id, string value)
    {
        xml.WriteStartElement("Property", Wix);
        xml.WriteAttributeString("Id", id);
        xml.WriteAttributeString("Value", Text(value));
        xml.WriteEndElement();
    }

    private static void WriteImport(XmlWriter xml, string project)
    {
        xml.WriteStartElement("Import");
        xml.WriteAttributeString("Project", Escape(project));
        xml.WriteEndElement();
    }

    /// <summary>Every folder that holds a published file, parents included, in ordinal order.</summary>
    private static List<string> Subfolders(IReadOnlyList<string> files)
    {
        var folders = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var folder = Path.GetDirectoryName(file);
            while (!string.IsNullOrEmpty(folder))
            {
                folders.Add(folder);
                folder = Path.GetDirectoryName(folder);
            }
        }

        return [.. folders];
    }

    private static string DirectoryId(List<string> folders, string folder) =>
        string.Create(CultureInfo.InvariantCulture, $"Folder{folders.IndexOf(folder) + 1}");

    /// <summary>A value WiX reads literally: its preprocessor would otherwise expand <c>$(…)</c>.</summary>
    private static string Text(string value) => value.Replace("$(", "$$(", StringComparison.Ordinal);

    /// <summary>A value MSBuild reads literally: its special characters as <c>%XX</c>.</summary>
    private static string Escape(string value)
    {
        var escaped = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if ("%*?@$();'".Contains(c, StringComparison.Ordinal))
            {
                escaped.Append(CultureInfo.InvariantCulture, $"%{(int)c:X2}");
            }
            else
            {
                escaped.Append(c);
            }
        }

        return escaped.ToString();
    }

    private static byte[] Xml(Action<XmlWriter> write)
    {
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = true,
            IndentChars = "  ",
            NewLineChars = "\n",
            OmitXmlDeclaration = true,
        };

        using var stream = new MemoryStream();
        using (var xml = XmlWriter.Create(stream, settings))
        {
            write(xml);
        }

        return [.. stream.ToArray(), (byte)'\n'];
    }
}
