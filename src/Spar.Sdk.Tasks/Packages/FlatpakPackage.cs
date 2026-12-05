using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;

namespace Spar.Sdk.Tasks.Packages;

/// <summary>The facts the app's Flatpak names, from the app's project.</summary>
internal sealed record FlatpakFacts(
    string AppId,
    string Name,
    string Developer,
    string Description,
    string Version,
    string License,
    string Architecture,
    string Executable,
    bool HasIcon,
    IReadOnlyList<string> Categories,
    string RuntimeVersion,
    IReadOnlyList<string> Permissions,
    RegistrationFacts Registration);

/// <summary>
/// The files Spar writes for the app's Flatpak (decision "M4a's decide-first questions", item 3; decision "Flatpak: the
/// user's choices"): flatpak-builder's manifest, on the GNOME runtime, and the tree its one module copies into
/// <c>/app</c>: the publication under <c>/app/lib/&lt;app id&gt;/</c> with the command in <c>/app/bin</c>, the desktop file,
/// the AppStream metainfo file and the icons. GTK 4 and WebKitGTK come with the runtime, so the app carries only its own
/// files. The sandbox's permissions are the display's and those Spar's own features use; anything more is the app's
/// <c>SparFlatpakPermissions</c>.
/// </summary>
internal static partial class FlatpakPackage
{
    public const string Runtime = "org.gnome.Platform";

    public const string Sdk = "org.gnome.Sdk";

    /// <summary>The source folder in the staging folder, copied into <c>/app</c> as it is.</summary>
    public const string FilesFolder = "files";

    /// <summary>
    /// The permissions every Spar app's sandbox gets: the display (Wayland, X11 where Wayland is missing, and the shared
    /// memory X11 needs), the GPU, and the D-Bus names Spar's own features call: the notification area's watcher and the
    /// tray's own item, whose name is <c>org.kde.StatusNotifierItem-&lt;pid&gt;-1</c> and the app is process 2 in its
    /// sandbox; the file manager, for "show in folder"; logind on the system bus, for sleep, wake, lock and unlock. The
    /// network, files outside the sandbox and devices are the app's to ask for (<c>SparFlatpakPermissions</c>).
    /// </summary>
    public static readonly string[] DefaultPermissions =
    [
        "--share=ipc",
        "--socket=wayland",
        "--socket=fallback-x11",
        "--device=dri",
        "--talk-name=org.kde.StatusNotifierWatcher",
        "--own-name=org.kde.StatusNotifierItem-2-1",
        "--talk-name=org.freedesktop.FileManager1",
        "--system-talk-name=org.freedesktop.login1",
    ];

    /// <summary>The argument the D-Bus service file starts the app with, so it knows D-Bus started it for a click.</summary>
    public const string DBusActivatedArgument = "--spar-dbus-activated";

    /// <summary>The manifest's file name in the staging folder.</summary>
    public static string ManifestFile(string appId) => appId + ".json";

    /// <summary>The publication's folder inside the sandbox.</summary>
    public static string InstallFolder(string appId) => "/app/lib/" + appId;

    /// <summary>
    /// Whether the app id can name a Flatpak: Flatpak takes the app ids Spar does (SPAR130) with at least three parts
    /// ("Names must contain at least 2 periods").
    /// </summary>
    public static bool IsFlatpakId(string appId) => appId.Count(c => c == '.') >= 2;

    /// <summary>
    /// <c>SparFlatpakPermissions</c> as a list of flatpak-builder's finish arguments, such as <c>--share=network</c> or
    /// <c>--filesystem=xdg-documents</c>: semicolon-separated, each a long option without spaces. Null, with the first
    /// entry that is not one in <paramref name="wrong"/>, otherwise.
    /// </summary>
    public static IReadOnlyList<string>? Permissions(string value, out string wrong)
    {
        wrong = "";
        var permissions = new List<string>();
        foreach (var entry in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!FinishArgument().IsMatch(entry))
            {
                wrong = entry;
                return null;
            }

            permissions.Add(entry);
        }

        return permissions;
    }

    /// <summary>The runtime's version as a Flatpak branch, such as <c>51</c>; null when it is not one.</summary>
    public static string? RuntimeVersion(string value)
    {
        var version = value.Trim();
        return BranchName().IsMatch(version) ? version : null;
    }

    /// <summary>
    /// The session bus's service file for the app's id (decision "The registration spike's proposals", item 8), which
    /// Flatpak exports when the app declares notifications: a click on one of its notifications after the app exited
    /// starts it through D-Bus, with <see cref="DBusActivatedArgument"/>. Flatpak rewrites <c>Exec</c> on export, as it
    /// does the desktop file's. The command is quoted for the service file's shell-like parser when it needs it.
    /// </summary>
    public static byte[] WriteDBusService(string appId, string executable)
    {
        var command = "/app/bin/" + executable;
        var quoted = command.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '.' or '_' or '-') ? command : LinuxPackage.ShellQuote(command);
        return Encoding.UTF8.GetBytes($"[D-BUS Service]\nName={appId}\nExec={quoted} {DBusActivatedArgument}\n");
    }

    /// <summary>
    /// flatpak-builder's manifest, as JSON: the runtime and SDK, the command, the sandbox's permissions (Spar's, then
    /// the app's, each once) and one module of the <c>simple</c> build system that copies the staged files into
    /// <c>/app</c> and links the command into <c>/app/bin</c>.
    /// </summary>
    public static byte[] WriteManifest(FlatpakFacts facts)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, NewLine = "\n" }))
        {
            json.WriteStartObject();
            json.WriteString("id", facts.AppId);
            json.WriteString("runtime", Runtime);
            json.WriteString("runtime-version", facts.RuntimeVersion);
            json.WriteString("sdk", Sdk);
            json.WriteString("command", facts.Executable);

            json.WriteStartArray("finish-args");
            foreach (var permission in DefaultPermissions.Concat(facts.Permissions).Distinct(StringComparer.Ordinal))
            {
                json.WriteStringValue(permission);
            }

            json.WriteEndArray();

            json.WriteStartArray("modules");
            json.WriteStartObject();
            json.WriteString("name", "app");
            json.WriteString("buildsystem", "simple");
            json.WriteStartArray("build-commands");
            json.WriteStringValue($"cp -a {FilesFolder}/. /app/");
            json.WriteStringValue("mkdir -p /app/bin");
            var target = $"../lib/{facts.AppId}/{facts.Executable}";
            json.WriteStringValue($"ln -s {LinuxPackage.ShellQuote(target)} {LinuxPackage.ShellQuote("/app/bin/" + facts.Executable)}");
            json.WriteEndArray();
            json.WriteStartArray("sources");
            json.WriteStartObject();
            json.WriteString("type", "dir");
            json.WriteString("path", FilesFolder);
            json.WriteString("dest", FilesFolder);
            json.WriteEndObject();
            json.WriteEndArray();
            json.WriteEndObject();
            json.WriteEndArray();

            json.WriteEndObject();
        }

        buffer.WriteByte((byte)'\n');
        return buffer.ToArray();
    }

    /// <summary>
    /// The AppStream metainfo file software centres and <c>flatpak info</c> read: the app id, its name, the
    /// description's first line as the summary and every line as a paragraph, the publisher as the developer, the
    /// licence when the project names one, the desktop file it launches, an empty content rating and the release with
    /// <paramref name="date"/>. The metainfo file itself is CC0-1.0, as AppStream asks.
    /// </summary>
    public static byte[] WriteMetainfo(FlatpakFacts facts, DateOnly date)
    {
        var lines = facts.Description.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
            .Select(line => line.Trim()).Where(line => line.Length > 0).ToList();
        var summary = lines.Count > 0 ? lines[0] : facts.Name;

        var settings = new XmlWriterSettings { Indent = true, IndentChars = "  ", NewLineChars = "\n", Encoding = new UTF8Encoding(false) };
        using var buffer = new MemoryStream();
        using (var xml = XmlWriter.Create(buffer, settings))
        {
            xml.WriteStartDocument();
            xml.WriteStartElement("component");
            xml.WriteAttributeString("type", "desktop-application");
            xml.WriteElementString("id", facts.AppId);
            xml.WriteElementString("name", facts.Name);
            xml.WriteElementString("summary", summary);
            if (facts.Developer.Length > 0)
            {
                xml.WriteStartElement("developer");
                xml.WriteAttributeString("id", DeveloperId(facts.AppId));
                xml.WriteElementString("name", facts.Developer);
                xml.WriteEndElement();
            }

            xml.WriteElementString("metadata_license", "CC0-1.0");
            if (facts.License.Length > 0)
            {
                xml.WriteElementString("project_license", facts.License);
            }

            xml.WriteStartElement("description");
            foreach (var line in lines.Count > 0 ? lines : [facts.Name])
            {
                xml.WriteElementString("p", line);
            }

            xml.WriteEndElement();

            xml.WriteStartElement("launchable");
            xml.WriteAttributeString("type", "desktop-id");
            xml.WriteString(facts.AppId + ".desktop");
            xml.WriteEndElement();

            xml.WriteStartElement("content_rating");
            xml.WriteAttributeString("type", "oars-1.1");
            xml.WriteEndElement();

            xml.WriteStartElement("releases");
            xml.WriteStartElement("release");
            xml.WriteAttributeString("version", facts.Version);
            xml.WriteAttributeString("date", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            xml.WriteEndElement();
            xml.WriteEndElement();

            xml.WriteEndElement();
            xml.WriteEndDocument();
        }

        buffer.WriteByte((byte)'\n');
        return buffer.ToArray();
    }

    /// <summary>The developer's id AppStream asks for: the app id's first two parts, its reverse domain.</summary>
    private static string DeveloperId(string appId) => string.Join('.', appId.Split('.').Take(2));

    // A long option of flatpak's finish arguments, with an optional value and no white space.
    [GeneratedRegex(@"^--[a-z][a-z-]*(=\S+)?$")]
    private static partial Regex FinishArgument();

    [GeneratedRegex("^[A-Za-z0-9._-]+$")]
    private static partial Regex BranchName();
}
