using Spar.Hosting;
using Spar.Linux.Registration;
using Spar.Registration;

namespace Spar.Linux;

/// <summary>
/// The bare executable's own registration on Linux (<c>docs/app-model.md</c> 3.25): the user's desktop file and MIME
/// types, never in a Development build, which would take the installed app's links and file types.
/// </summary>
internal sealed partial class LinuxApp
{
    private IRegistrationStore? _registrationStore;

    /// <summary>The store this run registers through, made once.</summary>
    private IRegistrationStore RegistrationStore => _registrationStore ??= SparDevelopment.IsSupported
        ? new UnavailableRegistrationStore("a Development build is never registered, so it never takes the installed app's links and file types")
        : XdgRegistrationStore.ForProcess(_app.AppId, _app.Catalog.AppAssembly);

    /// <summary><c>--spar-unregister</c>: removes the registration and returns the exit code, before any window or check.</summary>
    private int Unregister() => Unregistration.Run(RegistrationStore, _log.Info, _log.Warn);
}
