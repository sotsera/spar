using Microsoft.Extensions.DependencyInjection;

namespace Spar;

/// <summary>The links and file types that open the app (<c>docs/app-model.md</c> 3.24; decision "M4b's decide-first questions", item 3).</summary>
public sealed partial class SparBuilder
{
    /// <summary>The link schemes <c>Program.cs</c> declared; empty without <see cref="DeepLinks"/>.</summary>
    internal DeepLinkOptions DeepLinkOptions { get; } = new();

    /// <summary>The file types <c>Program.cs</c> declared; empty without <see cref="FileTypes"/>.</summary>
    internal FileTypesOptions FileTypesOptions { get; } = new();

    /// <summary>The app's <see cref="OnOpen(Func{OpenRequest, IServiceProvider, CancellationToken, ValueTask})"/> handler, if any.</summary>
    internal Func<OpenRequest, IServiceProvider, CancellationToken, ValueTask>? OpenHandler { get; private set; }

    /// <summary>The bare executable's registration as <see cref="Registration"/> declared it; null without it.</summary>
    internal RegistrationOptions? RegistrationChoice { get; private set; }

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

    /// <summary>
    /// Receives each link and each set of files that opens the app: on the launch that starts it, once the main
    /// window's page has called <c>ready()</c>, and on every later launch, after Spar has shown and focused the main
    /// window. It runs off the window's UI thread, one launch at a time with the relaunches, with the app's root
    /// services; the token is cancelled when the app stops. Spar checked only the link's scheme and that each file
    /// existed: the rest is untrusted input.
    /// </summary>
    public SparBuilder OnOpen(Func<OpenRequest, IServiceProvider, CancellationToken, ValueTask> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        OpenHandler = handler;
        return this;
    }

    /// <summary>The open handler when it finishes at once.</summary>
    public SparBuilder OnOpen(Action<OpenRequest, IServiceProvider> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return OnOpen((request, services, _) =>
        {
            handler(request, services);
            return ValueTask.CompletedTask;
        });
    }

    /// <summary>
    /// Lets the app register itself for the current user when it is shipped as a bare executable, which no installer
    /// registers: its declared link schemes and file types, and, with
    /// <see cref="RegistrationOptions.InstalledAppsEntry"/>, an entry in Windows Settings' installed apps. Skipped where an
    /// installer registered the app; written again when the executable moves. Registering a link scheme lets any web
    /// page or program start the app with a link of its choosing (<c>docs/app-model.md</c> 3.25).
    /// </summary>
    public SparBuilder Registration(Action<RegistrationOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var options = RegistrationChoice ?? new RegistrationOptions();
        configure(options);
        RegistrationChoice = options;
        return this;
    }

    /// <summary>The setup of the bare executable's registration, as a singleton the hosts' services read.</summary>
    internal void ResolveRegistration(Runtime.SparCatalog catalog) =>
        Services.AddSingleton(Spar.Registration.RegistrationSetup.For(this, catalog));

    /// <summary>A launch queue for this app's relaunch and open handlers and its declared schemes.</summary>
    internal Hosting.RelaunchQueue CreateLaunchQueue(Microsoft.Extensions.Logging.ILogger logger) =>
        new(RelaunchHandler, logger, OpenHandler, DeepLinkOptions.Schemes, NotificationHandler);
}
