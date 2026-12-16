using CommandDotNet;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Plugin.Sample.HostFixture;

[Command("fixture-text")]
public sealed class HostFixtureTextCommand : ICliPluginCapability
{
    [DefaultCommand]
    public int Execute()
    {
        Console.WriteLine("Human-readable output.");
        return 0;
    }
}
