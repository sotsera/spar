using System.Globalization;

namespace Spar;

/// <summary>
/// An app's version, as its project's <c>Version</c> gives it (<c>1.4.0</c>, <c>2.0.0-preview.3</c>), ordered as SemVer
/// orders versions: by the numbers, then a prerelease before its release, prerelease labels compared part by part. Up to
/// four numbers are read (<c>1.2.3.4</c>), a missing one counting as 0; build metadata after <c>+</c> is ignored, so two
/// builds of one version are equal. <c>spar.OnUpgrade</c> receives two (<c>docs/app-model.md</c> 3.23).
/// </summary>
/// <param name="Major">The first number.</param>
/// <param name="Minor">The second number, 0 when the version has one.</param>
/// <param name="Patch">The third number, 0 when the version has fewer.</param>
/// <param name="Revision">The fourth number, 0 when the version has fewer.</param>
/// <param name="Prerelease">The label after <c>-</c>, such as <c>preview.3</c>; null for a release.</param>
public sealed record AppVersion(int Major, int Minor, int Patch, int Revision = 0, string? Prerelease = null) : IComparable<AppVersion>
{
    public static bool operator <(AppVersion left, AppVersion right) => left.CompareTo(right) < 0;

    public static bool operator >(AppVersion left, AppVersion right) => left.CompareTo(right) > 0;

    public static bool operator <=(AppVersion left, AppVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >=(AppVersion left, AppVersion right) => left.CompareTo(right) >= 0;

    /// <summary>Reads a version; throws <see cref="FormatException"/> naming the text when it is not one.</summary>
    public static AppVersion Parse(string text) =>
        TryParse(text, out var version)
            ? version
            : throw new FormatException($"'{text}' is not a version: use one to four numbers separated by dots, with an optional -prerelease label, such as 1.4.0 or 2.0.0-preview.3.");

    /// <summary>Reads a version, or returns false when <paramref name="text"/> is not one.</summary>
    public static bool TryParse(string? text, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out AppVersion? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim();
        var build = value.IndexOf('+', StringComparison.Ordinal);
        if (build >= 0)
        {
            value = value[..build];
        }

        string? prerelease = null;
        var dash = value.IndexOf('-', StringComparison.Ordinal);
        if (dash >= 0)
        {
            prerelease = value[(dash + 1)..];
            value = value[..dash];
            if (!ValidPrerelease(prerelease))
            {
                return false;
            }
        }

        var parts = value.Split('.');
        if (parts.Length is < 1 or > 4)
        {
            return false;
        }

        var numbers = new int[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0 || !parts[i].All(char.IsAsciiDigit)
                || !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
            {
                return false;
            }
        }

        version = new AppVersion(numbers[0], numbers[1], numbers[2], numbers[3], prerelease);
        return true;
    }

    public int CompareTo(AppVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var numbers = (Major, Minor, Patch, Revision).CompareTo((other.Major, other.Minor, other.Patch, other.Revision));
        if (numbers != 0)
        {
            return numbers;
        }

        // A release follows its prereleases.
        return (Prerelease, other.Prerelease) switch
        {
            (null, null) => 0,
            (null, _) => 1,
            (_, null) => -1,
            var (mine, theirs) => ComparePrerelease(mine, theirs),
        };
    }

    /// <summary>The version as a project writes it: three numbers, a fourth when it is not 0, and the label.</summary>
    public override string ToString()
    {
        var numbers = Revision == 0 ? $"{Major}.{Minor}.{Patch}" : $"{Major}.{Minor}.{Patch}.{Revision}";
        return Prerelease is null ? numbers : $"{numbers}-{Prerelease}";
    }

    /// <summary>SemVer's rule: identifier by identifier, numbers by value and before words, a shorter list first.</summary>
    private static int ComparePrerelease(string mine, string theirs)
    {
        var left = mine.Split('.');
        var right = theirs.Split('.');
        for (var i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            var leftNumber = long.TryParse(left[i], NumberStyles.None, CultureInfo.InvariantCulture, out var a);
            var rightNumber = long.TryParse(right[i], NumberStyles.None, CultureInfo.InvariantCulture, out var b);
            var compared = (leftNumber, rightNumber) switch
            {
                (true, true) => a.CompareTo(b),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.CompareOrdinal(left[i], right[i]),
            };
            if (compared != 0)
            {
                return compared;
            }
        }

        return left.Length.CompareTo(right.Length);
    }

    private static bool ValidPrerelease(string label) =>
        label.Split('.').All(part => part.Length > 0 && part.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'));
}
