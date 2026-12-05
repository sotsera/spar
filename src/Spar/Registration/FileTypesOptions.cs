namespace Spar;

/// <summary>One file type the app opens, as <c>Program.cs</c> declared it.</summary>
/// <param name="Extension">The extension, lower-case with its dot.</param>
/// <param name="Description">The text Explorer and the file manager show for the type.</param>
/// <param name="IsDefault">Whether the app asks to be the type's default program.</param>
/// <param name="MimeType">The MIME type the app named for Linux, or null for the one Spar defines.</param>
internal sealed record FileTypeDeclaration(string Extension, string Description, bool IsDefault, string? MimeType);

/// <summary>
/// The file types that open the app from Explorer or the file manager (<c>docs/app-model.md</c> 3.24), declared in
/// <c>Program.cs</c> with <c>spar.FileTypes(f =&gt; f.Add(".sqlrecipe", "SQL Server recipe"))</c>. The build reads
/// them for every package, so each value is a constant.
/// </summary>
public sealed class FileTypesOptions
{
    private readonly List<FileTypeDeclaration> _types = [];

    internal FileTypesOptions()
    {
    }

    /// <summary>The declared types, in the order declared.</summary>
    internal IReadOnlyList<FileTypeDeclaration> Types => _types;

    /// <summary>
    /// A file type the app opens: its extension (a dot, then 1 to 30 lower-case ASCII letters and digits) and the
    /// description people see. It is offered in "Open with" only, unless <paramref name="configure"/> calls
    /// <see cref="FileTypeOptions.Default"/>. Types the system runs itself (<c>.exe</c>, <c>.lnk</c>, <c>.desktop</c> and
    /// others) are refused. Any file can be opened with the app, so what it holds is the app's to check.
    /// </summary>
    public FileTypesOptions Add(string extension, string description, Action<FileTypeOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(extension);
        ArgumentNullException.ThrowIfNull(description);
        if (RegistrationRules.ExtensionProblem(extension) is { } problem)
        {
            throw new ArgumentException(problem + ".", nameof(extension));
        }

        if (RegistrationRules.DescriptionProblem(description) is { } descriptionProblem)
        {
            throw new ArgumentException(descriptionProblem + ".", nameof(description));
        }

        if (_types.Exists(type => type.Extension == extension))
        {
            throw new ArgumentException($"The file type '{extension}' is declared twice.", nameof(extension));
        }

        var options = new FileTypeOptions();
        configure?.Invoke(options);
        _types.Add(new FileTypeDeclaration(extension, description, options.IsDefault, options.Mime));
        return this;
    }
}

/// <summary>The options of one declared file type.</summary>
public sealed class FileTypeOptions
{
    internal FileTypeOptions()
    {
    }

    internal bool IsDefault { get; private set; }

    internal string? Mime { get; private set; }

    /// <summary>
    /// Asks to be the type's default program, rather than one offered in "Open with": the MSI sets it, and so does the
    /// bare executable's own registration. Windows keeps a program the user chose; an MSIX cannot set it, so Windows
    /// asks the user; on Linux the desktop environment chooses.
    /// </summary>
    public FileTypeOptions Default()
    {
        IsDefault = true;
        return this;
    }

    /// <summary>
    /// The type's MIME type on Linux, when the system already defines one, such as <c>"application/sql"</c>. Without
    /// it, Spar's packages define <c>application/x-&lt;app id&gt;-&lt;extension&gt;</c> with the type's description.
    /// </summary>
    public FileTypeOptions MimeType(string mimeType)
    {
        ArgumentNullException.ThrowIfNull(mimeType);
        if (RegistrationRules.MimeTypeProblem(mimeType) is { } problem)
        {
            throw new ArgumentException(problem + ".", nameof(mimeType));
        }

        Mime = mimeType;
        return this;
    }
}
