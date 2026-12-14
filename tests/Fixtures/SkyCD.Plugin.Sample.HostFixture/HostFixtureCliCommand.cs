using CommandDotNet;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Plugin.Sample.HostFixture;

[Command("fixture-records")]
public sealed class HostFixtureCliCommand : ICliPluginCapability
{
    [DefaultCommand]
    public int Execute()
    {
        Console.WriteLine("""{"records":[]}""");
        return 0;
    }
}
