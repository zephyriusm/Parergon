using Parergon.Updates;
using Xunit;

namespace Parergon.Updates.Tests;

public sealed class AppVersionTests
{
    [Theory]
    [InlineData("1.0.0", 1, 0, 0)]
    [InlineData("v1.2.3", 1, 2, 3)]
    [InlineData("V12.34.56", 12, 34, 56)]
    [InlineData(" 2.0.10+build.42 ", 2, 0, 10)]
    public void TryParse_accepts_valid_three_part_versions(string raw, int major, int minor, int patch)
    {
        Assert.True(AppVersion.TryParse(raw, out var version));
        Assert.Equal(new AppVersion(major, minor, patch), version);
        Assert.Equal($"{major}.{minor}.{patch}", version.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1.0")]
    [InlineData("1.0.0.1")]
    [InlineData("v01.2.3")]
    [InlineData("1.02.3")]
    [InlineData("1.2.03")]
    [InlineData("v1.2.3-beta.1")]
    [InlineData("-1.0.0")]
    [InlineData("v1.2.x")]
    public void TryParse_rejects_invalid_or_prerelease_versions(string? raw)
    {
        Assert.False(AppVersion.TryParse(raw, out _));
    }

    [Fact]
    public void Comparison_operators_order_versions_semantically()
    {
        var v100 = new AppVersion(1, 0, 0);
        var v101 = new AppVersion(1, 0, 1);
        var v110 = new AppVersion(1, 1, 0);
        var v200 = new AppVersion(2, 0, 0);

        Assert.True(v100 < v101);
        Assert.True(v101 < v110);
        Assert.True(v110 < v200);
        Assert.True(v200 > v110);
        Assert.True(v100 <= new AppVersion(1, 0, 0));
        Assert.True(v200 >= new AppVersion(2, 0, 0));
    }
}
