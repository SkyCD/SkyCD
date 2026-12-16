using CommandDotNet;
using SkyCD.SDK.Capabilities.Cli;

namespace SkyCD.Plugin.Sample.HostFixture;

[Command("fixture-records")]
public sealed class HostFixtureCliCommand : ICliPluginCapability, ISupportsJsonOutput
{
    public bool JsonOutput { get; set; }

    [DefaultCommand]
    public int Execute()
    {
        Console.WriteLine(JsonOutput ? """{"records":[]}""" : "No records.");
        return 0;
    }
}
