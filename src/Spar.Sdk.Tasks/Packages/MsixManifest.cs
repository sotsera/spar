using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace Spar.Sdk.Tasks.Packages;

/// <summary>The facts an MSIX package's manifest names, from the app's project.</summary>
internal sealed record MsixFacts(
    string AppId,
    string DisplayName,
    string Publisher,
    string PublisherDisplayName,
    string Description,
    string Version,
    string Architecture,
    string Executable,
    RegistrationFacts Registration);

/// <summary>
/// The MSIX manifest Spar writes (decisions "MSIX needs Windows 11; Windows 10 gets the MSI or the bare executable" and
/// "M4a's decide-first questions", items 2 and 3): one full-trust desktop application, Windows 11 at least, and the
/// app's data root (<c>%LOCALAPPDATA%\&lt;app id&gt;</c>) excluded from MSIX's file-system redirection, so the packaged
/// app, the bare executable and the MSI's copy share one data root that stays when the package is removed.
/// </summary>
internal static partial class MsixManifest
{
    /// <summary>Windows 11's first build: the redirection's exclusion needs it.</summary>
    public const string MinVersion = "10.0.22000.0";

    /// <summary>The newest Windows the manifest was checked on (the packaging spike, Windows 11 26100).</summary>
    public const string MaxVersionTested = "10.0.26100.0";

    /// <summary>The logos, by file and size in pixels: the store logo, and the two the Start menu and the taskbar show.</summary>
    public static readonly (string File, int Size)[] Logos =
    [
        ("Assets\\StoreLogo.png", 50),
        ("Assets\\Square44x44Logo.png", 44),
        ("Assets\\Square150x150Logo.png", 150),
    ];

    private const string Foundation = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
    private const string Uap = "http://schemas.microsoft.com/appx/manifest/uap/windows10";
    private const string Uap3 = "http://schemas.microsoft.com/appx/manifest/uap/windows10/3";
    private const string Restricted = "http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities";
    private const string Virtualization = "http://schemas.microsoft.com/appx/manifest/virtualization/windows10";
    private const string Desktop = "http://schemas.microsoft.com/appx/manifest/desktop/windows10";
    private const string Com = "http://schemas.microsoft.com/appx/manifest/com/windows10";

    /// <summary>
    /// The package's name: the app id, its underscores as hyphens (MSIX allows letters, digits, dots and hyphens; an app
    /// id has no hyphen, so two app ids never give one name). Null when it is longer than MSIX's 50 characters.
    /// </summary>
    public static string? PackageName(string appId)
    {
        var name = appId.Replace('_', '-');
        return name.Length is >= 3 and <= 50 ? name : null;
    }

    /// <summary>
    /// The package's version, four numbers of at most 65535 from the project's <c>FileVersion</c> (by default the
    /// version's numbers and 0); null when it is not.
    /// </summary>
    public static string? PackageVersion(string fileVersion)
    {
        var parts = fileVersion.Trim().Split('.');
        if (parts.Length is < 1 or > 4)
        {
            return null;
        }

        var numbers = new int[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0
                || !parts[i].All(char.IsAsciiDigit)
                || !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i])
                || numbers[i] > ushort.MaxValue)
            {
                return null;
            }
        }

        return string.Join('.', numbers);
    }

    /// <summary>Whether <paramref name="publisher"/> starts as a certificate subject does, such as <c>CN=Contoso, O=Contoso, C=US</c>.</summary>
    public static bool IsPublisher(string publisher) => SubjectPattern().IsMatch(publisher);

    /// <summary>The manifest's XML, UTF-8 with LF line ends.</summary>
    public static byte[] Write(MsixFacts facts)
    {
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = true,
            IndentChars = "  ",
            NewLineChars = "\n",
        };

        using var stream = new MemoryStream();
        using (var xml = XmlWriter.Create(stream, settings))
        {
            xml.WriteStartDocument();
            xml.WriteStartElement("Package", Foundation);
            xml.WriteAttributeString("xmlns", "uap", null, Uap);
            xml.WriteAttributeString("xmlns", "uap3", null, Uap3);
            xml.WriteAttributeString("xmlns", "rescap", null, Restricted);
            xml.WriteAttributeString("xmlns", "virtualization", null, Virtualization);
            xml.WriteAttributeString("xmlns", "desktop", null, Desktop);
            xml.WriteAttributeString("xmlns", "com", null, Com);
            xml.WriteAttributeString("IgnorableNamespaces", "uap uap3 rescap virtualization desktop com");

            xml.WriteStartElement("Identity", Foundation);
            xml.WriteAttributeString("Name", PackageName(facts.AppId));
            xml.WriteAttributeString("Publisher", facts.Publisher);
            xml.WriteAttributeString("Version", facts.Version);
            xml.WriteAttributeString("ProcessorArchitecture", facts.Architecture);
            xml.WriteEndElement();

            WriteProperties(xml, facts);

            xml.WriteStartElement("Dependencies", Foundation);
            xml.WriteStartElement("TargetDeviceFamily", Foundation);
            xml.WriteAttributeString("Name", "Windows.Desktop");
            xml.WriteAttributeString("MinVersion", MinVersion);
            xml.WriteAttributeString("MaxVersionTested", MaxVersionTested);
            xml.WriteEndElement();
            xml.WriteEndElement();

            xml.WriteStartElement("Resources", Foundation);
            xml.WriteStartElement("Resource", Foundation);
            xml.WriteAttributeString("Language", "en-us");
            xml.WriteEndElement();
            xml.WriteEndElement();

            WriteApplication(xml, facts);

            xml.WriteStartElement("Capabilities", Foundation);
            WriteCapability(xml, "runFullTrust");
            WriteCapability(xml, "unvirtualizedResources");
            xml.WriteEndElement();

            xml.WriteEndElement();
            xml.WriteEndDocument();
        }

        return [.. stream.ToArray(), (byte)'\n'];
    }

    private static void WriteProperties(XmlWriter xml, MsixFacts facts)
    {
        xml.WriteStartElement("Properties", Foundation);
        xml.WriteElementString("DisplayName", Foundation, facts.DisplayName);
        xml.WriteElementString("PublisherDisplayName", Foundation, facts.PublisherDisplayName);
        xml.WriteElementString("Logo", Foundation, Logos[0].File);

        // The data root stays the real %LOCALAPPDATA%\<app id> (the packaging spike): the app id itself, as the host
        // names the folder, not the package name.
        xml.WriteStartElement("virtualization", "FileSystemWriteVirtualization", Virtualization);
        xml.WriteStartElement("virtualization", "ExcludedDirectories", Virtualization);
        xml.WriteElementString("virtualization", "ExcludedDirectory", Virtualization, $"$(KnownFolder:LocalAppData)\\{facts.AppId}");
        xml.WriteEndElement();
        xml.WriteEndElement();

        xml.WriteEndElement();
    }

    private static void WriteApplication(XmlWriter xml, MsixFacts facts)
    {
        xml.WriteStartElement("Applications", Foundation);
        xml.WriteStartElement("Application", Foundation);
        xml.WriteAttributeString("Id", "App");
        xml.WriteAttributeString("Executable", facts.Executable);
        xml.WriteAttributeString("EntryPoint", "Windows.FullTrustApplication");

        xml.WriteStartElement("uap", "VisualElements", Uap);
        xml.WriteAttributeString("DisplayName", facts.DisplayName);
        xml.WriteAttributeString("Description", facts.Description);
        xml.WriteAttributeString("BackgroundColor", "transparent");
        xml.WriteAttributeString("Square150x150Logo", Logos[2].File);
        xml.WriteAttributeString("Square44x44Logo", Logos[1].File);
        xml.WriteEndElement();

        WriteExtensions(xml, facts);

        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    /// <summary>
    /// The link schemes and file types (<c>docs/app-model.md</c> 3.24): <c>uap3:Protocol</c> and
    /// <c>uap3:FileTypeAssociation</c>, whose <c>Parameters</c> start the executable with Spar's own argument and one
    /// link or path, as the MSI's keys do; one process per file (<c>MultiSelectModel</c> <c>Document</c>), handed to the
    /// running instance. An MSIX cannot make itself a type's default program: Windows asks the user.
    /// </summary>
    private static void WriteExtensions(XmlWriter xml, MsixFacts facts)
    {
        if (facts.Registration.IsEmpty)
        {
            return;
        }

        xml.WriteStartElement("Extensions", Foundation);
        foreach (var scheme in facts.Registration.Schemes)
        {
            xml.WriteStartElement("uap", "Extension", Uap);
            xml.WriteAttributeString("Category", "windows.protocol");
            xml.WriteStartElement("uap3", "Protocol", Uap3);
            xml.WriteAttributeString("Name", scheme);
            xml.WriteAttributeString("Parameters", "--spar-link \"%1\"");
            xml.WriteElementString("uap", "DisplayName", Uap, facts.DisplayName);
            xml.WriteEndElement();
            xml.WriteEndElement();
        }

        foreach (var type in facts.Registration.FileTypes)
        {
            xml.WriteStartElement("uap", "Extension", Uap);
            xml.WriteAttributeString("Category", "windows.fileTypeAssociation");
            xml.WriteStartElement("uap3", "FileTypeAssociation", Uap3);
            xml.WriteAttributeString("Name", type.Extension[1..]);
            xml.WriteAttributeString("Parameters", "--spar-file \"%1\"");
            xml.WriteAttributeString("MultiSelectModel", "Document");
            xml.WriteElementString("uap", "DisplayName", Uap, type.Description);
            xml.WriteStartElement("uap", "SupportedFileTypes", Uap);
            xml.WriteElementString("uap", "FileType", Uap, type.Extension);
            xml.WriteEndElement();
            xml.WriteEndElement();
            xml.WriteEndElement();
        }

        if (facts.Registration.Notifications)
        {
            WriteToastActivator(xml, facts);
        }

        xml.WriteEndElement();
    }

    /// <summary>
    /// The toast activator (decision "The registration spike's proposals", items 1 and 2; <c>docs/app-model.md</c> 3.26):
    /// a COM server, the executable with <c>-ToastActivated</c>, whose one class the running app registers itself, and the
    /// toasts' activation naming that class. Its CLSID is the app id's (<see cref="ToastActivatorId"/>), as the MSI's and
    /// the bare executable's are.
    /// </summary>
    private static void WriteToastActivator(XmlWriter xml, MsixFacts facts)
    {
        var clsid = ToastActivatorId.For(facts.AppId).ToString("D").ToUpperInvariant();
        var name = facts.DisplayName + " notifications";

        xml.WriteStartElement("com", "Extension", Com);
        xml.WriteAttributeString("Category", "windows.comServer");
        xml.WriteStartElement("com", "ComServer", Com);
        xml.WriteStartElement("com", "ExeServer", Com);
        xml.WriteAttributeString("Executable", facts.Executable);
        xml.WriteAttributeString("Arguments", ToastActivatorId.Argument);
        xml.WriteAttributeString("DisplayName", name);
        xml.WriteStartElement("com", "Class", Com);
        xml.WriteAttributeString("Id", clsid);
        xml.WriteAttributeString("DisplayName", name);
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndElement();

        xml.WriteStartElement("desktop", "Extension", Desktop);
        xml.WriteAttributeString("Category", "windows.toastNotificationActivation");
        xml.WriteStartElement("desktop", "ToastNotificationActivation", Desktop);
        xml.WriteAttributeString("ToastActivatorCLSID", clsid);
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static void WriteCapability(XmlWriter xml, string name)
    {
        xml.WriteStartElement("rescap", "Capability", Restricted);
        xml.WriteAttributeString("Name", name);
        xml.WriteEndElement();
    }

    /// <summary>A common name first, as a certificate's subject starts; makeappx checks the rest, and signing that it matches.</summary>
    [GeneratedRegex(@"^\s*CN\s*=\s*\S", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SubjectPattern();
}
