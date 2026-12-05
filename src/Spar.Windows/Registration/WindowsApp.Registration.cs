using Spar.Hosting;
using Spar.Registration;
using Spar.Windows.Registration;

namespace Spar.Windows;

/// <summary>
/// The bare executable's own registration on Windows (<c>docs/app-model.md</c> 3.25): the current user's registry,
/// never in a Development build, which would take the installed app's links and file types.
/// </summary>
internal sealed partial class WindowsApp
{
    private IRegistrationStore? _registrationStore;

    /// <summary>The store this run registers through, made once.</summary>
    private IRegistrationStore RegistrationStore => _registrationStore ??= SparDevelopment.IsSupported
        ? new UnavailableRegistrationStore("a Development build is never registered, so it never takes the installed app's links and file types")
        : RegistryRegistrationStore.ForProcess(_app.AppId);

    /// <summary><c>--spar-unregister</c>: removes the registration and returns the exit code, before any window or check.</summary>
    private int Unregister()
    {
        var exitCode = Unregistration.Run(RegistrationStore, _log.Info, _log.Warn);
        UnregisterToasts();
        return exitCode;
    }
}
