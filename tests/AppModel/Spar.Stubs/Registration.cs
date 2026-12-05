namespace Spar;

public sealed partial class SparBuilder
{
    internal DeepLinkOptions DeepLinkOptions { get; } = new();

    internal FileTypesOptions FileTypesOptions { get; } = new();

    /// <summary>The link schemes that open the app; read by the build, so constants only.</summary>
    public SparBuilder DeepLinks(Action<DeepLinkOptions> configure)
    {
        configure(DeepLinkOptions);
        return this;
    }

    /// <summary>The file types that open the app; read by the build, so constants only.</summary>
    public SparBuilder FileTypes(Action<FileTypesOptions> configure)
    {
        configure(FileTypesOptions);
        return this;
    }
}

/// <summary>The link schemes that open the app.</summary>
public sealed class DeepLinkOptions
{
    private readonly List<string> _schemes = [];

    internal DeepLinkOptions()
    {
    }

    /// <summary>A scheme, lower-case, without the ':'; schemes the system or the browser owns are refused.</summary>
    public DeepLinkOptions Scheme(string scheme)
    {
        _schemes.Add(scheme);
        return this;
    }
}

/// <summary>The file types that open the app.</summary>
public sealed class FileTypesOptions
{
    private readonly List<(string Extension, string Description, FileTypeOptions Options)> _types = [];

    internal FileTypesOptions()
    {
    }

    /// <summary>A file type, offered in "Open with" unless its options ask to be the default program.</summary>
    public FileTypesOptions Add(string extension, string description, Action<FileTypeOptions>? configure = null)
    {
        var options = new FileTypeOptions();
        configure?.Invoke(options);
        _types.Add((extension, description, options));
        return this;
    }
}

/// <summary>The options of one file type.</summary>
public sealed class FileTypeOptions
{
    internal FileTypeOptions()
    {
    }

    internal bool IsDefault { get; private set; }

    internal string? Mime { get; private set; }

    /// <summary>Asks to be the type's default program.</summary>
    public FileTypeOptions Default()
    {
        IsDefault = true;
        return this;
    }

    /// <summary>A MIME type the system already defines, for Linux.</summary>
    public FileTypeOptions MimeType(string mimeType)
    {
        Mime = mimeType;
        return this;
    }
}

/// <summary>A link or files that opened the app.</summary>
public sealed record OpenRequest
{
    internal OpenRequest(Uri? link, IReadOnlyList<string> files, bool isFirstLaunch)
    {
        Link = link;
        Files = files;
        IsFirstLaunch = isFirstLaunch;
    }

    /// <summary>The link, when a link opened the app.</summary>
    public Uri? Link { get; }

    /// <summary>The files' full paths, when files opened the app.</summary>
    public IReadOnlyList<string> Files { get; }

    /// <summary>Whether this launch started the app.</summary>
    public bool IsFirstLaunch { get; }
}

public sealed partial class SparBuilder
{
    internal Func<OpenRequest, IServiceProvider, CancellationToken, ValueTask>? OpenHandler { get; private set; }

    /// <summary>Receives each link and each set of files that opens the app.</summary>
    public SparBuilder OnOpen(Func<OpenRequest, IServiceProvider, CancellationToken, ValueTask> handler)
    {
        OpenHandler = handler;
        return this;
    }

    /// <summary>The open handler when it finishes at once.</summary>
    public SparBuilder OnOpen(Action<OpenRequest, IServiceProvider> handler) => OnOpen((request, services, _) =>
    {
        handler(request, services);
        return ValueTask.CompletedTask;
    });
}

/// <summary>The bare executable's own registration.</summary>
public sealed class RegistrationOptions
{
    internal RegistrationOptions()
    {
    }

    internal bool RegistersOnFirstStart { get; private set; }

    internal bool HasInstalledAppsEntry { get; private set; }

    /// <summary>Registers the app on its first start, without asking.</summary>
    public RegistrationOptions OnFirstStart()
    {
        RegistersOnFirstStart = true;
        return this;
    }

    /// <summary>Adds the app to Windows Settings' installed apps.</summary>
    public RegistrationOptions InstalledAppsEntry()
    {
        HasInstalledAppsEntry = true;
        return this;
    }
}

/// <summary>The bare executable's own registration: its state, registering and removing it.</summary>
public interface IAppRegistration
{
    AppRegistrationState State { get; }

    Task RegisterAsync(CancellationToken cancellationToken = default);

    Task RemoveAsync(CancellationToken cancellationToken = default);
}

/// <summary>The state of the bare executable's own registration.</summary>
public enum AppRegistrationState
{
    NotRegistered,
    Registered,
    Installed,
    Unavailable,
}

public sealed partial class SparBuilder
{
    internal RegistrationOptions? RegistrationChoice { get; private set; }

    /// <summary>Lets the app register itself for the current user when it is shipped as a bare executable.</summary>
    public SparBuilder Registration(Action<RegistrationOptions> configure)
    {
        var options = RegistrationChoice ?? new RegistrationOptions();
        configure(options);
        RegistrationChoice = options;
        return this;
    }
}
