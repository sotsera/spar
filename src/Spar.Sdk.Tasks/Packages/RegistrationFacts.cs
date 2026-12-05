using System.Text;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Spar.Generator;

namespace Spar.Sdk.Tasks.Packages;

/// <summary>One declared file type, as the packages register it.</summary>
/// <param name="Extension">The extension, lower-case with its dot.</param>
/// <param name="Description">The text Explorer and the file manager show.</param>
/// <param name="IsDefault">Whether the app asks to be the type's default program.</param>
/// <param name="MimeType">The type's MIME type on Linux: the app's, or the one Spar defines.</param>
/// <param name="DefinesMimeType">Whether the packages define <see cref="MimeType"/> (true unless the app named a type the system knows).</param>
internal sealed record PackageFileType(string Extension, string Description, bool IsDefault, string MimeType, bool DefinesMimeType);

/// <summary>
/// The link schemes, file types and notifications <c>Program.cs</c> declares (<c>docs/app-model.md</c> 3.24 and 3.26),
/// passed from the client step, which reads them, to the package steps, which register them, through one file under
/// the variant's <c>obj/</c>: a line <c>notifications</c> when it declares them, a line per scheme
/// (<c>scheme&#9;sqltool</c>) and per file type (<c>type&#9;.sqlrecipe&#9;default&#9;-&#9;SQL Server recipe</c>: the
/// extension, <c>default</c> or <c>open-with</c>, the app's MIME type or <c>-</c>, the description last). The rules (<see cref="RegistrationRules"/>) keep tabs and line breaks out of every value.
/// </summary>
internal sealed record RegistrationFacts(IReadOnlyList<string> Schemes, IReadOnlyList<FileTypeRead> FileTypes)
{
    public static RegistrationFacts None { get; } = new([], []);

    /// <summary>Whether <c>Program.cs</c> declares <c>spar.Notifications()</c>: the Windows packages then register the toast's COM activator.</summary>
    public bool Notifications { get; init; }

    public bool IsEmpty => Schemes.Count == 0 && FileTypes.Count == 0 && !Notifications;

    /// <summary>The file's text, LF line ends; empty when nothing is declared.</summary>
    public string Write()
    {
        var text = new StringBuilder();
        if (Notifications)
        {
            text.Append("notifications\n");
        }

        foreach (var scheme in Schemes)
        {
            text.Append("scheme\t").Append(scheme).Append('\n');
        }

        foreach (var type in FileTypes)
        {
            text.Append("type\t").Append(type.Extension)
                .Append('\t').Append(type.IsDefault ? "default" : "open-with")
                .Append('\t').Append(type.MimeType ?? "-")
                .Append('\t').Append(type.Description).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>The facts in a file <see cref="Write"/> made; null when a line is not one it writes.</summary>
    public static RegistrationFacts? Parse(string text)
    {
        var schemes = new List<string>();
        var types = new List<FileTypeRead>();
        var notifications = false;
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.TrimEnd('\r').Split('\t');
            switch (fields)
            {
                case ["notifications"]:
                    notifications = true;
                    break;
                case ["scheme", var scheme]:
                    schemes.Add(scheme);
                    break;
                case ["type", var extension, "default" or "open-with", var mimeType, var description]:
                    types.Add(new FileTypeRead(extension, description, fields[2] == "default", mimeType == "-" ? null : mimeType));
                    break;
                default:
                    return null;
            }
        }

        return new RegistrationFacts(schemes, types) { Notifications = notifications };
    }

    /// <summary>
    /// The facts a package step was given: none when <paramref name="file"/> is empty, as for a project that is not an
    /// app; null after logging <paramref name="code"/> when the file the client step writes is missing or unreadable.
    /// </summary>
    public static RegistrationFacts? Load(TaskEnvironment environment, string file, TaskLoggingHelper log, string code)
    {
        if (file.Trim().Length == 0)
        {
            return None;
        }

        var path = environment.GetAbsolutePath(file);
        if (!File.Exists(path))
        {
            log.LogError("Spar.App", code, null, null, 0, 0, 0, 0,
                "The package needs the link schemes and file types the build reads from Program.cs, and {0} is missing: build the app before packaging it.", path.Value);
            return null;
        }

        if (Parse(File.ReadAllText(path)) is not { } facts)
        {
            log.LogError("Spar.App", code, null, null, 0, 0, 0, 0,
                "{0} is not the list of link schemes and file types the build writes: build the app again.", path.Value);
            return null;
        }

        return facts;
    }

    /// <summary>The file types with the MIME type each package lists for them on Linux.</summary>
    public IReadOnlyList<PackageFileType> PackageTypes(string appId) =>
    [
        .. FileTypes.Select(type => new PackageFileType(
            type.Extension,
            type.Description,
            type.IsDefault,
            type.MimeType ?? RegistrationRules.DefaultMimeType(appId, type.Extension),
            type.MimeType is null)),
    ];
}
