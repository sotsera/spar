namespace Spar;

/// <summary>
/// The bare executable's own registration (<c>docs/app-model.md</c> 3.25): its state, and registering or removing it
/// when the user asks. A singleton, any thread. Only an app that declares <c>spar.Registration(…)</c> can register.
/// </summary>
public interface IAppRegistration
{
    /// <summary>Whether the app is registered, read when asked.</summary>
    AppRegistrationState State { get; }

    /// <summary>
    /// Registers the app for the current user, or writes its registration again. Throws
    /// <see cref="InvalidOperationException"/> when <see cref="State"/> is <see cref="AppRegistrationState.Installed"/>
    /// or <see cref="AppRegistrationState.Unavailable"/>.
    /// </summary>
    Task RegisterAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes the registration; the executable and the app's data stay. Nothing happens when the app is not registered.
    /// Throws <see cref="InvalidOperationException"/> when <see cref="State"/> is
    /// <see cref="AppRegistrationState.Installed"/> or <see cref="AppRegistrationState.Unavailable"/>.
    /// </summary>
    Task RemoveAsync(CancellationToken cancellationToken = default);
}

/// <summary>The state of the bare executable's own registration.</summary>
public enum AppRegistrationState
{
    /// <summary>The app can register, and is not registered.</summary>
    NotRegistered,

    /// <summary>The app registered itself, for the current user.</summary>
    Registered,

    /// <summary>An installer registered the app (an MSIX, an MSI, a deb, an rpm or a Flatpak): its own removal applies.</summary>
    Installed,

    /// <summary>
    /// This run cannot register: the app does not declare <c>spar.Registration(…)</c>, or it is a Development build, or
    /// its per-user folder was moved (a black-box test's), which the registry does not follow. The log says which.
    /// </summary>
    Unavailable,
}
