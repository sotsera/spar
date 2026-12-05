namespace Spar;

/// <summary>
/// The bare executable's own registration (<c>docs/app-model.md</c> 3.25), declared in <c>Program.cs</c> with
/// <c>spar.Registration(r =&gt; r.OnFirstStart())</c>: for an app shipped as a single executable, which no installer
/// registers. It writes, for the current user only, what the app already declares: its link schemes and file types.
/// Registering a scheme lets any web page or program start the app with a link of its choosing.
/// </summary>
public sealed class RegistrationOptions
{
    internal RegistrationOptions()
    {
    }

    internal bool RegistersOnFirstStart { get; private set; }

    internal bool HasInstalledAppsEntry { get; private set; }

    /// <summary>
    /// Registers the app on its first start, without asking. Without it, only <see cref="IAppRegistration.RegisterAsync"/>
    /// registers it, from a page button for instance. Once removed, the app is not registered again on a later start.
    /// </summary>
    public RegistrationOptions OnFirstStart()
    {
        RegistersOnFirstStart = true;
        return this;
    }

    /// <summary>
    /// Adds the app to Windows Settings' installed apps, whose "Uninstall" removes the registration (the executable
    /// stays where the user put it). Policy can hide that page, so the app keeps its own way to remove it
    /// (<see cref="IAppRegistration.RemoveAsync"/>). Linux has no such list: the desktop file is the app's entry there.
    /// </summary>
    public RegistrationOptions InstalledAppsEntry()
    {
        HasInstalledAppsEntry = true;
        return this;
    }
}
