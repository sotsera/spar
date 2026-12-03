namespace Spar;

/// <summary>
/// Which file types the app may open with their default program (<c>docs/app-model.md</c> 6.6), declared in
/// <c>Program.cs</c> with <c>spar.Shell(s => s.AllowOpening(".csv", ".pdf"))</c> and read at start. Nothing opens by
/// default. A type the OS reports as able to run code (<c>AssocIsDangerous</c> on Windows; on Linux a file with an
/// execute bit, a <c>.desktop</c> file, or an executable's content type) stays refused even when declared, unless the app
/// declares it with <see cref="AllowDangerous"/>.
/// </summary>
public sealed class ShellOptions
{
    private readonly HashSet<string> _allowed = new(StringComparer.Ordinal);
    private readonly HashSet<string> _dangerous = new(StringComparer.Ordinal);

    internal ShellOptions()
    {
    }

    /// <summary>The extensions the app opens, lower-case with their dot.</summary>
    internal IReadOnlySet<string> Allowed => _allowed;

    /// <summary>The extensions the app opens even though the OS reports them as able to run code.</summary>
    internal IReadOnlySet<string> Dangerous => _dangerous;

    /// <summary>File types the app opens with their default program, by extension (<c>".csv"</c>); case does not matter.</summary>
    public ShellOptions AllowOpening(params string[] extensions)
    {
        ArgumentNullException.ThrowIfNull(extensions);
        foreach (var extension in extensions)
        {
            _ = _allowed.Add(Normalize(extension));
        }

        return this;
    }

    /// <summary>
    /// A type the OS reports as able to run code, opened all the same: a <c>.reg</c> file merges into the registry and
    /// a <c>.bat</c> file runs commands, with the user's rights, when the user confirms nothing. Declare one only when the
    /// app made the file itself and the user expects it to run.
    /// </summary>
    public ShellOptions AllowDangerous(string extension)
    {
        var normalized = Normalize(extension);
        _ = _allowed.Add(normalized);
        _ = _dangerous.Add(normalized);
        return this;
    }

    /// <summary>An extension as Spar compares it: a dot, then 1 to 31 letters, digits, '-' or '_', lower-case.</summary>
    private static string Normalize(string extension)
    {
        ArgumentNullException.ThrowIfNull(extension);
        var valid = extension.Length is >= 2 and <= 32
            && extension[0] == '.'
            && extension.AsSpan(1).IndexOfAnyExcept(Letters) < 0;
        if (!valid)
        {
            throw new ArgumentException($"A file type is an extension such as \".csv\": a dot, then letters, digits, '-' or '_'; \"{extension}\" is not.", nameof(extension));
        }

        return extension.ToLowerInvariant();
    }

    private static readonly System.Buffers.SearchValues<char> Letters =
        System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_");
}
