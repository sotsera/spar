namespace Spar;

/// <summary>The links and file types that open the app (<c>docs/app-model.md</c> 3.24; decision "M4b's decide-first questions", item 3).</summary>
public sealed partial class SparBuilder
{
    /// <summary>The link schemes <c>Program.cs</c> declared; empty without <see cref="DeepLinks"/>.</summary>
    internal DeepLinkOptions DeepLinkOptions { get; } = new();

    /// <summary>The file types <c>Program.cs</c> declared; empty without <see cref="FileTypes"/>.</summary>
    internal FileTypesOptions FileTypesOptions { get; } = new();

    /// <summary>
    /// The link schemes that open the app, which every package registers. The build reads them from
    /// <c>Program.cs</c>, so write this call as a statement of its own directly in the configuration, with constants.
    /// </summary>
    public SparBuilder DeepLinks(Action<DeepLinkOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(DeepLinkOptions);
        return this;
    }

    /// <summary>
    /// The file types that open the app from Explorer or the file manager, which every package registers. The build
    /// reads them from <c>Program.cs</c>, so write this call as a statement of its own directly in the configuration,
    /// with constants.
    /// </summary>
    public SparBuilder FileTypes(Action<FileTypesOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(FileTypesOptions);
        return this;
    }
}
