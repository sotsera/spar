namespace Spar;

public sealed partial class SparBuilder
{
    /// <summary>The upgrade hook, or null when the app declared none.</summary>
    internal Func<AppVersion, AppVersion, IServiceProvider, ValueTask>? UpgradeHandler { get; private set; }

    /// <summary>Whether this version may start on data a newer version wrote (<see cref="AllowDowngrade"/>).</summary>
    internal bool DowngradeAllowed { get; private set; }

    /// <summary>
    /// Runs once when this version of the app starts on data an older version used (<c>docs/app-model.md</c> 3.23), with
    /// the two versions and the app's services in a scope of their own: once the services exist and before any window,
    /// after the settings records have read their files. Spar records the version in the data root
    /// (<c>app-version.json</c>) when the hook returns; a hook that throws stops the start with exit code 11 and the
    /// start-up message, records nothing, and runs again at the next start, so make it safe to run again over its own
    /// partial work. Without this call a newer version records itself and starts.
    /// </summary>
    public SparBuilder OnUpgrade(Func<AppVersion, AppVersion, IServiceProvider, ValueTask> upgrade)
    {
        ArgumentNullException.ThrowIfNull(upgrade);
        UpgradeHandler = upgrade;
        return this;
    }

    /// <summary>The upgrade hook when it finishes at once.</summary>
    public SparBuilder OnUpgrade(Action<AppVersion, AppVersion, IServiceProvider> upgrade)
    {
        ArgumentNullException.ThrowIfNull(upgrade);
        return OnUpgrade((from, to, services) =>
        {
            upgrade(from, to, services);
            return ValueTask.CompletedTask;
        });
    }

    /// <summary>
    /// Lets this version start on data a newer version of the app wrote. Without this call such a start stops with exit
    /// code 12 and the start-up message, since an older version may not read what a newer one wrote, and writing it
    /// could lose what the newer version keeps. The record keeps the newer version, so going back to it runs no upgrade.
    /// </summary>
    public SparBuilder AllowDowngrade()
    {
        DowngradeAllowed = true;
        return this;
    }
}
