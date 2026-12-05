// This file is compiled into Spar and, linked, into Spar.Generator (netstandard2.0), whose copy the package steps use, so
// the run-time checks, the build's (SPAR113) and the packages' are one rule. Keep it to APIs both targets have.
namespace Spar;

/// <summary>
/// The rules for the link schemes and file types an app declares (<c>docs/app-model.md</c> 3.24; decision "M4b's
/// decide-first questions", item 3), shared by the runtime, the build's analyzer (SPAR113) and the package steps, so
/// the three agree. Each check returns why a value is refused, or null. Written for netstandard2.0 as well, which the
/// generator targets.
/// </summary>
internal static class RegistrationRules
{
    /// <summary>The longest description a file type may have: Explorer and file managers show it in one line.</summary>
    public const int DescriptionLength = 100;

    /// <summary>Schemes the system or the browser owns; an app that declared one would take over its links.</summary>
    private static readonly string[] ReservedSchemes =
    [
        "about", "blob", "data", "file", "ftp", "http", "https", "javascript", "mailto", "res", "search", "shell", "sms",
        "spar", "tel", "urn", "vbscript", "view-source", "ws", "wss",
    ];

    /// <summary>Prefixes of the schemes Windows and its apps own.</summary>
    private static readonly string[] ReservedSchemePrefixes = ["ms-", "microsoft-"];

    /// <summary>
    /// File types the system runs itself or that point to other programs: an app listed for one could make it open
    /// in the app, or stop it running, so none can be declared.
    /// </summary>
    private static readonly string[] RefusedExtensions =
    [
        ".appimage", ".appinstaller", ".appx", ".bat", ".cmd", ".com", ".cpl", ".desktop", ".exe", ".hta", ".jse", ".lnk",
        ".msc", ".msi", ".msix", ".msp", ".msu", ".pif", ".reg", ".scr", ".url", ".vbe", ".vbs", ".wsf", ".wsh",
    ];

    /// <summary>Why <paramref name="scheme"/> cannot be declared, or null.</summary>
    public static string? SchemeProblem(string scheme)
    {
        var shaped = scheme.Length is >= 2 and <= 63 && IsLower(scheme[0]);
        for (var i = 1; shaped && i < scheme.Length; i++)
        {
            var c = scheme[i];
            shaped = IsLower(c) || IsDigit(c) || c is '+' or '-' or '.';
        }

        if (!shaped)
        {
            return $"'{scheme}' is not a link scheme: lower-case ASCII, a letter then letters, digits, '+', '-' or '.', 2 to 63 characters, without the ':'";
        }

        if (Contains(ReservedSchemes, scheme) || StartsWithAny(scheme, ReservedSchemePrefixes))
        {
            return $"'{scheme}' is a scheme the system or the browser owns: declare one that names the app";
        }

        return null;
    }

    /// <summary>Why <paramref name="extension"/> cannot be declared as a file type, or null.</summary>
    public static string? ExtensionProblem(string extension)
    {
        var shaped = extension.Length is >= 2 and <= 31 && extension[0] == '.';
        for (var i = 1; shaped && i < extension.Length; i++)
        {
            shaped = IsLower(extension[i]) || IsDigit(extension[i]);
        }

        if (!shaped)
        {
            return $"'{extension}' is not a file type: a dot, then 1 to 30 lower-case ASCII letters and digits, such as \".sqlrecipe\"";
        }

        if (Contains(RefusedExtensions, extension))
        {
            return $"'{extension}' is a file type the system runs itself or that points to another program, so no app can declare it";
        }

        return null;
    }

    /// <summary>Why <paramref name="description"/> cannot describe a file type, or null.</summary>
    public static string? DescriptionProblem(string description)
    {
        if (description.Trim().Length == 0 || description.Length > DescriptionLength || description.Trim() != description)
        {
            return $"A file type's description is the text Explorer and the file manager show: 1 to {DescriptionLength} characters, without spaces at either end";
        }

        foreach (var c in description)
        {
            if (char.IsControl(c))
            {
                return "A file type's description is one line of text, without tabs, line breaks or other control characters";
            }
        }

        return null;
    }

    /// <summary>Why <paramref name="mimeType"/> cannot be a file type's MIME type, or null.</summary>
    public static string? MimeTypeProblem(string mimeType)
    {
        var slash = mimeType.IndexOf('/');
        var shaped = slash > 0
            && slash < mimeType.Length - 1
            && mimeType.Length <= 127
            && IsToken(mimeType, 0, slash)
            && IsToken(mimeType, slash + 1, mimeType.Length);
        return shaped
            ? null
            : $"'{mimeType}' is not a MIME type: lower-case, a type and a subtype separated by '/', such as \"application/sql\"";
    }

    /// <summary>The MIME type Spar defines for a type the app declares without one: <c>application/x-&lt;app id&gt;-&lt;extension&gt;</c>, lower-case.</summary>
    public static string DefaultMimeType(string appId, string extension) =>
        "application/x-" + appId.ToLowerInvariant() + "-" + extension.Substring(1);

    private static bool IsToken(string text, int start, int end)
    {
        if (!IsLower(text[start]) && !IsDigit(text[start]))
        {
            return false;
        }

        for (var i = start + 1; i < end; i++)
        {
            var c = text[i];
            if (!IsLower(c) && !IsDigit(c) && c is not ('-' or '.' or '+' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Contains(string[] values, string value)
    {
        foreach (var candidate in values)
        {
            if (candidate == value)
            {
                return true;
            }
        }

        return false;
    }

    private static bool StartsWithAny(string text, string[] prefixes)
    {
        foreach (var prefix in prefixes)
        {
            if (text.Length >= prefix.Length && string.CompareOrdinal(text, 0, prefix, 0, prefix.Length) == 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsLower(char c) => c is >= 'a' and <= 'z';

    private static bool IsDigit(char c) => c is >= '0' and <= '9';
}
