using CommandDotNet;
using SkyCD.SDK.Console;

namespace SkyCD.Plugin.Sample.HostFixture;

[Command("fixture-text")]
public sealed class HostFixtureTextCommand : IConsolePluginCapability
{
    [DefaultCommand]
    public int Execute()
    {
        Console.WriteLine("Human-readable output.");
        return 0;
    }
}
