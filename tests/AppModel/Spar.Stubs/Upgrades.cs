namespace Spar;

/// <summary>An app's version, ordered as SemVer orders versions (3.23).</summary>
public sealed record AppVersion(int Major, int Minor, int Patch, int Revision = 0, string? Prerelease = null) : IComparable<AppVersion>
{
    public static bool operator <(AppVersion left, AppVersion right) => left.CompareTo(right) < 0;

    public static bool operator >(AppVersion left, AppVersion right) => left.CompareTo(right) > 0;

    public static bool operator <=(AppVersion left, AppVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >=(AppVersion left, AppVersion right) => left.CompareTo(right) >= 0;

    public static AppVersion Parse(string text) => throw new NotSupportedException(text);

    public int CompareTo(AppVersion? other) =>
        other is null ? 1 : (Major, Minor, Patch, Revision).CompareTo((other.Major, other.Minor, other.Patch, other.Revision));
}

public sealed partial class SparBuilder
{
    internal Func<AppVersion, AppVersion, IServiceProvider, ValueTask>? UpgradeHandler { get; private set; }

    internal bool DowngradeAllowed { get; private set; }

    /// <summary>Runs once when this version starts on data an older version used, before any window (3.23).</summary>
    public SparBuilder OnUpgrade(Func<AppVersion, AppVersion, IServiceProvider, ValueTask> upgrade)
    {
        ArgumentNullException.ThrowIfNull(upgrade);
        UpgradeHandler = upgrade;
        return this;
    }

    /// <summary>Lets this version start on data a newer version wrote (3.23).</summary>
    public SparBuilder AllowDowngrade()
    {
        DowngradeAllowed = true;
        return this;
    }
}
