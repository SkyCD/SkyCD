using Xunit;

namespace SkyCD.Cli.Tests;

public sealed class CliTextTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ResolveHelp_PassesBlankTextThrough(string? text) =>
        Assert.Equal(text, CliText.ResolveHelp(text));

    [Fact]
    public void ResolveResource_ReturnsNullForUnknownMembers() =>
        Assert.Null(CliText.ResolveResource("definitely-not-a-cli-resource"));
}
