namespace Spar.Tests.Upgrades;

/// <summary>
/// The app's version as the data root records it (decision "M4a's decide-first questions", item 7): read from a
/// project's <c>Version</c>, written back the same way, and ordered as SemVer orders versions.
/// </summary>
public sealed class AppVersionTests
{
    [Theory]
    [InlineData("1.4.0", 1, 4, 0, 0, null)]
    [InlineData("2", 2, 0, 0, 0, null)]
    [InlineData("1.2", 1, 2, 0, 0, null)]
    [InlineData("1.2.3.4", 1, 2, 3, 4, null)]
    [InlineData(" 2.0.0-preview.3 ", 2, 0, 0, 0, "preview.3")]
    [InlineData("1.0.0-rc-1+build.7", 1, 0, 0, 0, "rc-1")]
    [InlineData("1.0.0+abc123", 1, 0, 0, 0, null)]
    public void A_project_version_is_read(string text, int major, int minor, int patch, int revision, string? prerelease)
    {
        Assert.True(AppVersion.TryParse(text, out var version));

        Assert.Equal(new AppVersion(major, minor, patch, revision, prerelease), version);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("v1.0")]
    [InlineData("1..0")]
    [InlineData("1.2.3.4.5")]
    [InlineData("1.0.0-")]
    [InlineData("1.0.0-a..b")]
    [InlineData("1.0.0-ä")]
    [InlineData("-1.0")]
    [InlineData("99999999999.0")]
    [InlineData("１.0")]
    public void Anything_else_is_not_a_version(string? text)
    {
        Assert.False(AppVersion.TryParse(text, out _));
        if (text is not null)
        {
            var thrown = Assert.Throws<FormatException>(() => AppVersion.Parse(text));
            Assert.Contains($"'{text}'", thrown.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("1.4.0", "1.4.0")]
    [InlineData("1.4", "1.4.0")]
    [InlineData("1.4.0.0", "1.4.0")]
    [InlineData("1.4.0.2", "1.4.0.2")]
    [InlineData("2.0.0-preview.3+sha", "2.0.0-preview.3")]
    public void A_version_is_written_as_a_project_writes_it(string text, string written)
    {
        Assert.Equal(written, AppVersion.Parse(text).ToString());
    }

    [Fact]
    public void Versions_follow_SemVer_precedence()
    {
        // SemVer 2.0.0's own example, then a fourth number and two numbers compared by value.
        string[] ordered =
        [
            "1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta", "1.0.0-beta.2", "1.0.0-beta.11",
            "1.0.0-rc.1", "1.0.0", "1.0.0.1", "1.0.1", "1.2.0", "1.10.0", "2.0.0",
        ];

        for (var i = 1; i < ordered.Length; i++)
        {
            var lower = AppVersion.Parse(ordered[i - 1]);
            var higher = AppVersion.Parse(ordered[i]);
            Assert.True(lower < higher, $"{lower} < {higher}");
            Assert.True(higher > lower, $"{higher} > {lower}");
            Assert.True(lower <= higher && higher >= lower);
        }
    }

    [Fact]
    public void Build_metadata_does_not_order()
    {
        var one = AppVersion.Parse("1.2.0+one");
        var other = AppVersion.Parse("1.2.0+other");

        Assert.Equal(0, one.CompareTo(other));
        Assert.Equal(one, other);
        Assert.Equal(1, one.CompareTo(null));
    }
}
