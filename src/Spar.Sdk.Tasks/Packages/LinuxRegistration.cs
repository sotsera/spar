using System.Text;
using System.Xml;

namespace Spar.Sdk.Tasks.Packages;

/// <summary>
/// The link schemes and file types in the Linux packages (<c>docs/app-model.md</c> 3.24; the registration spike): the
/// desktop file lists them in <c>MimeType</c> and starts the app with Spar's own argument and GIO's list of URIs
/// (<c>--spar-open %U</c>: a desktop file has one placeholder for links and files both), and a shared-mime-info file
/// defines the MIME types Spar names, with their descriptions, their glob and the app's icon. The deb's and the rpm's
/// <c>desktop-file-utils</c> and <c>shared-mime-info</c> index both when the package is installed; a Flatpak exports
/// them from <c>/app/share</c>.
/// </summary>
internal static class LinuxRegistration
{
    /// <summary>What the desktop file's <c>Exec</c> adds after the executable when the app declares anything.</summary>
    public const string OpenArguments = " --spar-open %U";

    private const string MimeInfo = "http://www.freedesktop.org/standards/shared-mime-info";

    /// <summary>The shared-mime-info file's path under a prefix (<c>/usr</c> for the deb and the rpm, <c>/app</c> in a Flatpak).</summary>
    public static string MimeInfoFile(string prefix, string appId) => $"{prefix}/share/mime/packages/{appId}.xml";

    /// <summary>The desktop file's <c>MimeType</c> entries: a scheme handler per scheme, then each file type's MIME type.</summary>
    public static IReadOnlyList<string> DesktopMimeTypes(string appId, RegistrationFacts registration) =>
    [
        .. registration.Schemes.Select(scheme => "x-scheme-handler/" + scheme),
        .. registration.PackageTypes(appId).Select(type => type.MimeType),
    ];

    /// <summary>
    /// The shared-mime-info file, UTF-8 with LF line ends, for the types whose MIME type Spar defines; null when the app
    /// names a known type for each, or declares none.
    /// </summary>
    public static byte[]? WriteMimeInfo(string appId, RegistrationFacts registration, bool hasIcon)
    {
        var defined = registration.PackageTypes(appId).Where(type => type.DefinesMimeType).ToList();
        if (defined.Count == 0)
        {
            return null;
        }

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
            xml.WriteStartElement("mime-info", MimeInfo);
            foreach (var type in defined)
            {
                xml.WriteStartElement("mime-type", MimeInfo);
                xml.WriteAttributeString("type", type.MimeType);
                xml.WriteElementString("comment", MimeInfo, type.Description);
                if (hasIcon)
                {
                    xml.WriteStartElement("icon", MimeInfo);
                    xml.WriteAttributeString("name", appId);
                    xml.WriteEndElement();
                }

                xml.WriteStartElement("glob", MimeInfo);
                xml.WriteAttributeString("pattern", "*" + type.Extension);
                xml.WriteEndElement();
                xml.WriteEndElement();
            }

            xml.WriteEndElement();
            xml.WriteEndDocument();
        }

        return [.. stream.ToArray(), (byte)'\n'];
    }
}
